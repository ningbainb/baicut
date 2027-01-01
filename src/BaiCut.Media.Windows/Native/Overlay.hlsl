// One draw per visible layer. Video is opaque BGRA or NV12, text and images
// already contain premultiplied alpha. The shared screen triangle needs no VB.
cbuffer Layer : register(b0)
{
    float4 rectangle;    // pixel origin and extent
    float4 rim;          // continuous corner, rim width, shadow sigma (zero for plain overlays), strength
    float4 crop;         // normalized origin and extent
    float4 appearance;   // opacity, type (premultiplied / opaque / NV12), 709, full range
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

float4 SamplePortrait(float2 uv)
{
    float4 pixel=SampleOverlay(uv);
    [branch] if (treatment.x==0) return pixel;
    // Colour-guided upsampling. Keep each half inside its texel centres
    // so bilinear filtering cannot mix coverage with the coefficients.
    uint mw,mh;
    portrait.GetDimensions(mw,mh);
    float2 coord=float2(uv.x,clamp(uv.y*.5,.5/mh,.5-.5/mh));
    float4 map=portrait.SampleLevel(linearClamp,coord,0);
    float4 guide=(portrait.SampleLevel(linearClamp,coord+float2(0,.5),0)*255-128)/32;
    float3 rgb=pixel.rgb/max(appearance.x,.00001);
    map.a=saturate(map.a+dot(guide,float4(rgb-.5,1)));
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
    [branch] if (rim.z==0) return SampleOverlay(uv);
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
