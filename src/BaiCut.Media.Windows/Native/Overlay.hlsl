// One draw per visible layer. Video is opaque BGRA or NV12, text and images
// already contain premultiplied alpha. The shared screen triangle needs no VB.
cbuffer Layer : register(b0)
{
    float4 rectangle;    // pixel origin and extent
    float4 rim;          // continuous corner, rim width, shadow sigma (zero for plain overlays), strength
    float4 crop;         // normalized origin and extent
    float4 appearance;   // opacity, type (premultiplied / opaque / NV12), 709, full range
    float4 rotation;
    float4 treatment;   // 0 original, 1 cutout, 2 background blur
};
Texture2D<float4> layer : register(t0);
Texture2D<float2> chroma : register(t1);
Texture2D<float4> portrait : register(t2);
SamplerState linearClamp : register(s0);
float3 PlaneSample(float2 uv)
{
    return float3(layer.SampleLevel(linearClamp, uv, 0).r, chroma.SampleLevel(linearClamp, uv, 0));
}

float4 SampleOverlay(float2 uv)
{
    [branch] if (appearance.y == 2)
    {
        // SDR NV12. Interpolate the original planes, then premultiply once.
        uint w, h;
        layer.GetDimensions(w,h);
        float2 footprint = abs(crop.zw) / rectangle.zw;
        float3 planes;
        [branch] if (any(footprint * float2(w,h) > 1.5))
        {
            // One draw for downscaled insets. Integrate four bilinear taps
            // across the footprint to limit aliasing in small preview tiles.
            float2 d = footprint * 0.25;
            float2 e = d * float2(1,-1);
            planes = (PlaneSample(uv-d) + PlaneSample(uv+d) +
                      PlaneSample(uv-e) + PlaneSample(uv+e)) * 0.25;
        }
        else planes = PlaneSample(uv);
        float y = planes.x;
        float2 c = planes.yz - 128.0/255.0;
        if (!appearance.w)
        {
            y = (y - 16.0/255.0) * (255.0/219.0);
            c *= 255.0/224.0;
        }
        float3 rgb = appearance.z ?
            y + float3(1.5748*c.y, -0.187324*c.x - 0.468124*c.y, 1.8556*c.x) :
            y + float3(1.4020*c.y, -0.344136*c.x - 0.714136*c.y, 1.7720*c.x);
        return float4(saturate(rgb), 1.0) * appearance.x;
    }
    float4 pixel = layer.SampleLevel(linearClamp, uv, 0);
    pixel.a = max(pixel.a, appearance.y);
    return pixel * appearance.x;
}

// Two 256x144 planes followed by one byte per model cell and a
// colour tables. BGRA swizzle restores packed byte order.
float PortraitByte(uint index)
{
    uint2 p=uint2((index>>2)&255,288+(index>>10));
    float4 bytes=portrait.Load(int3(p,0)).bgra;
    return bytes[index&3];
}

float4 SamplePortrait(float2 uv)
{
    float4 pixel=SampleOverlay(uv);
    [branch] if (treatment.x==0) return pixel;
    uint mw,mh;
    portrait.GetDimensions(mw,mh);
    float2 coord=float2(uv.x,clamp(uv.y*144,.5,143.5)/mh);
    float4 map=portrait.SampleLevel(linearClamp,coord,0);
    float4 guide=(portrait.SampleLevel(linearClamp,coord+float2(0,144.0/mh),0)*255-128)/32;
    float3 rgb=saturate(pixel.rgb/max(appearance.x,.00001));
    float delta=dot(guide,float4(rgb-.5,1));
    // Same steep-projection guard as PortraitDetail.Refine.
    if(delta<0)
    {
        float fragile=saturate((dot(guide.rgb,guide.rgb)-1)/2.25);
        float soft=4*map.a*(1-map.a);
        float highlight=saturate((dot(rgb,float3(1,2,1))*255-560)/96);
        delta*=1-highlight*fragile*soft*soft*soft*soft;
    }
    map.a=saturate(map.a+delta);
    [branch] if(treatment.z>0)
    {
        uint2 cell=min((uint2)(saturate(uv)*float2(256,144)),uint2(255,143));
        float4 local=portrait.Load(int3(cell.x,144+cell.y,0));
        bool edge=any(abs(local*255-128)>.5);
        float confidence=PortraitByte(cell.y*256+cell.x);
        int3 sample8=(int3)(rgb*255+.5);
        [branch] if(treatment.y>0)
        {
            uint3 levels=(uint3)sample8>>4;
            uint key=(levels.r<<8)|(levels.g<<4)|levels.b;
            float score=PortraitByte(256*144+key);
            float support=saturate((score-.14)*3.4)*saturate(map.a*4+(edge?.76:0));
            float veto=saturate((.045-score)*24)*(edge?.32:1)*saturate((1-confidence)*8);
            float a=map.a+.78*(1-map.a)*support-.95*map.a*veto;
            if(edge&&confidence>a)a=lerp(a,sqrt(confidence),.58*saturate((confidence-a)*4));
            map.a=lerp(map.a,a,treatment.y);
        }
        [branch] if(edge)
        {
            int spread=max(sample8.r,max(sample8.g,sample8.b))-min(sample8.r,min(sample8.g,sample8.b));
            int3 differences=int3(sample8.r-sample8.g,sample8.g-sample8.b,spread);
            uint3 code=uint3(((differences+255)*32+127)/255)+uint3(0,65,130)+256*144+4096;
            float evidence=((PortraitByte(code.x)+PortraitByte(code.y)+PortraitByte(code.z))*255-384)/96;
            float boost=saturate((evidence-.5)*.86)*saturate(confidence*2+.33);
            float reject=saturate((-.25-evidence)*.8)*saturate((1-confidence)*5);
            float support=.42*saturate(1-1.2*map.a)*(treatment.z-treatment.y)+.74*treatment.y;
            map.a+=(1-map.a)*boost*support-map.a*reject*.44*treatment.y*saturate(1.9-map.a*2.2);
        }
    }
    [branch] if (treatment.x==1) return pixel*map.a;
    return float4(lerp(map.rgb*appearance.x,pixel.rgb,map.a),pixel.a);
}

// DogSC ContinuousCornerMask (648c2d7, MIT). Evaluate the 3.2-power
// superellipse only at the four shoulders. Curvature transitions to a
// true circle near full roundness. Distance is in output pixels.
float ApertureDistance(float2 p, float2 halfSize, float radius)
{
    float2 edge = abs(p) - halfSize;
    float limit = min(halfSize.x,halfSize.y);
    float r = min(radius,limit);
    if (r<=0.001) return max(edge.x,edge.y);
    if (r>=limit-0.25 && abs(halfSize.x-halfSize.y)<0.25) return length(p)-limit;
    float capsule = saturate((r/max(limit,1)-0.85)/0.15);
    float e = lerp(min(r*1.5,limit),r,capsule);
    float2 q = edge + e;
    [branch] if (min(q.x,q.y)<=0) return max(edge.x,edge.y);
    float2 uv=max(q/e,0.000001);
    float2 gradient=pow(uv,2.2);
    float distance=(dot(gradient,uv)-1)*e*rsqrt(max(dot(gradient,gradient),1e-10))/3.2;
    return lerp(distance,length(q)-e,capsule);
}

float4 OverlayColor(float4 position : SV_Position) : SV_Target
{
    float2 local = (position.xy - rectangle.xy) / rectangle.zw;
    float2 uv = crop.xy + local * crop.zw;
    if(any(rotation))uv=.5+float2(dot(rotation.xy,uv-.5),dot(rotation.zw,uv-.5));
    [branch] if (rim.z==0)
    {
        if(treatment.w>0 && (any(uv<0) || uv.x>treatment.w || uv.y>1)) return 0;
        return SampleOverlay(uv);
    }
    float2 halfSize=rectangle.zw*0.5;
    float2 p=position.xy-rectangle.xy-halfSize;
    float inner=saturate(0.5-ApertureDistance(p,halfSize,rim.x));
    [branch] if (inner>=1) return SamplePortrait(uv);
    [branch] if (treatment.x==1) return inner>0?SamplePortrait(uv)*inner:0;
    float2 outside=halfSize+rim.y;
    float outer=rim.y>0?saturate(0.5-ApertureDistance(p,outside,rim.x+rim.y)):inner;
    outer=max(inner,outer);
    float shadow=0;
    [branch] if (outer<1 && rim.w>0)
    {
        // Approximate the Gaussian half-plane integral on the outer contour.
        // No blurred intermediate surface, CPU mask, or second video pass.
        float2 edge=abs(p-float2(0,rim.z*(8.0/14.0)))-outside;
        float reach=min(rim.x+rim.y,min(outside.x,outside.y));
        float d=length(max(edge+reach,0))+min(max(edge.x,edge.y)+reach,0)-reach;
        float t=clamp(d/rim.z,-3.0,3.0);
        shadow=rim.w/(1+exp2(2.302*t*(1+0.044715*t*t)));
    }
    float3 rgb=(outer-inner)*appearance.x;
    [branch] if (inner>0) rgb+=SamplePortrait(uv).rgb*inner;
    return float4(rgb,appearance.x*(outer+(1-outer)*shadow));
}
