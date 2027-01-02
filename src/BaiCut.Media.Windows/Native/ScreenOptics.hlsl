// DogSC ScreenOpticsRenderer.swift, MIT. See docs/upstream.md and third-party notices.
// Isolated imagery after pan, zoom, crop, depth and cursor, before captions and overlays.
cbuffer ScreenConstants : register(b0)
{
    float2 size;
    float seconds;
    float zoom;
    float style;
    float amount;
    float scanlines;
    float reserved;
    float2 focus;
    float2 origin;
    float4 inverseTilt, centerDepth, pivotLight;
    float4 flow0, flow1, flow2;
    float4 backgroundA, backgroundB;
    float4 rotation;
};
Texture2D<float4> inputFrame : register(t0);
SamplerState linearClamp : register(s0);
float4 ScreenVertex(uint index : SV_VertexID) : SV_Position
{
    return float4((index == 1) ? 3 : -1, (index == 2) ? -3 : 1, 0, 1);
}
float noise(float2 xy)
{
    float3 q = frac(xy.xyx * float3(.1031, .1030, .0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}
float3 readPixel(float2 pixel)
{
    float2 uv=pixel/size;
    if(any(rotation))uv=.5+float2(dot(rotation.xy,uv-.5),dot(rotation.zw,uv-.5));
    return inputFrame.SampleLevel(linearClamp,uv,0).rgb;
}
float4 ScreenLook(float2 pos)
{
    if (style == 0) return float4(readPixel(pos), 1);
    float2 uv = pos / size;
    float2 p = uv * 2 - 1;
    float unit = min(size.x, size.y);
    float a = amount;
    float3 color;
    [branch] if (style == 1)
    {
        float2 warped = pos + (pos - .5 * size) * (.0575 * a * (dot(p,p) - 1));
        float2 radial = warped / size * 2 - 1;
        float lines = cos((warped.y-origin.y) * 6.283185 / (max(3.2, unit/284) * zoom));
        float band = frac(1 - warped.y/size.y - seconds * .18) - .5;
        float shade = 1 - a * (.24 * scanlines * (1 + lines) + .23 * dot(radial,radial) - .055 * exp(-90 * band * band));
        color = readPixel(warped) * float3(1 - .07*a, 1, 1 - .04*a) * shade;
        // D3D targets a rectangular clip. Fade subpixel coverage at the curved tube edge.
        float2 edge = min(warped, size-warped);
        color *= saturate(min(edge.x,edge.y) + .5);
    }
    else if (style == 2)
    {
        float y = (origin.y - pos.y) / unit;
        float phase = frac(y*.46 + seconds*.19 + .5) - .5;
        float tracking = exp(-phase * phase * 1600);
        float drift = sin(seconds*2.7 + y*5) + .35*sin(seconds*4.4 - y*13);
        float2 center = pos + float2(a*unit*(.00065*drift + .0032*tracking),0);
        float2 lag = float2(unit*a*(.0018 + tracking*.0009),0);
        float3 sampleY = readPixel(center);
        float3 weights = float3(.299,.587,.114);
        float luma = dot(sampleY,weights);
        float3 chroma = lerp(sampleY, .6*readPixel(center-lag)+.4*readPixel(center+lag), .74*a);
        float clock = seconds*18;
        float tick = fmod(floor(clock),79);
        float2 grain = floor(uv*float2(740,420));
        float snow = lerp(noise(grain+tick),noise(grain+fmod(tick+1,79)),smoothstep(0,1,frac(clock)))-.5;
        float bias = .022 + .012*tracking + snow*(.015+.035*tracking);
        color = luma*(1-.17*a) + a*bias + (chroma-dot(chroma,weights))*(1-.24*a);
        color *= float3(1-.035*a,1,1+.028*a);
    }
    else if (style == 3)
    {
        float2 delta = pos-focus;
        float bulge = saturate(1-dot(delta,delta)/(.72*.72*unit*unit));
        color = readPixel(pos - delta*(.58*a*bulge*bulge));
    }
    else if (style == 4)
    {
        float3 base = readPixel(pos);
        float tick = floor(seconds*24);
        float grain = noise(floor(pos/max(unit/810,1)+float2(17,31)*fmod(tick,97)))-.5;
        float luma = dot(base,float3(.2126,.7152,.0722));
        float3 stock = lerp(luma,base,.84)*float3(1.02,.96,.84);
        stock += float3(.018,.022,.029)*saturate(1-luma);
        stock += grain*(.017+.13*sqrt(saturate(luma)))+(noise(float2(tick,1))-.5)*.012;
        color = lerp(base,stock,a);
    }
    else if (style == 5)
    {
        float3 base = readPixel(pos);
        float pitch = max(6,unit/155)*zoom;
        float2 f = frac((pos-origin)/pitch + .5);
        float3 sub = abs(f.x-float3(.16667,.5,.83333))*6;
        float vertical = abs(f.y-.5)*2;
        float3 emitters = 1-smoothstep(.57,1.13,sqrt(sub*sub+.8*pow(vertical,6)));
        float3 cell = lerp(base,readPixel(pos+(.5-f)*pitch),.44);
        float3 led = cell*(.50+1.12*emitters)*(1-.36*smoothstep(.75,1,vertical));
        color = lerp(base,led,a*smoothstep(.13,.53,length(pos-focus)/unit));
    }
    else
    {
        float radius = length(p);
        float power = a*smoothstep(.55,1.32,radius)*smoothstep(.17,.44,length(pos-focus)/unit);
        float2 axis = float2(.894427,.447214);
        float side = dot(p,axis);
        float2 normal = (p+.35*axis*side)/max(radius,.01);
        float2 glass = pos-normal*(power*.012*unit);
        float2 spread = normal*(power*.0032*unit);
        color = float3(readPixel(glass+spread).r,readPixel(glass).g,readPixel(glass-spread).b);
        float bevel = .5+.5*cos(7*side+1.6);
        float3 tint = .5+.5*cos(5*side+float3(0,2.094,4.189));
        color = lerp(color,.06+.85*tint,power*(.10+.22*bevel));
    }
    return float4(saturate(color),1);
}

// Inverse homography in normalized coordinates. Limit shutter reach to avoid
// long streaks and retain the detail at the pivot when the card rotates.
float2 address(float2 uv)
{
    float2 p=uv-centerDepth.xy;
    float2 q=float2(dot(p,inverseTilt.xy),dot(p,inverseTilt.zw));
    return pivotLight.xy + q/max(.12,1+dot(centerDepth.zw,q));
}
float3 framed(float2 uv, float3 paper)
{
    float2 st=address(uv);
    float2 border=min(st,1-st)*size;
    float edge=min(border.x,border.y);
    float3 image=readPixel(st*size);
    return lerp(paper,image,saturate(edge+.5));
}
float4 ScreenColor(float4 raster : SV_Position) : SV_Target
{
    [branch] if (reserved == 0) return ScreenLook(raster.xy);
    float2 uv=raster.xy/size;
    float2 p=uv*2-1;
    float2 st=address(uv);
    float3 paper=lerp(backgroundA.rgb,backgroundB.rgb,(uv.x+uv.y)*.5);
    float2 border=min(st,1-st)*size;
    float edge=min(border.x,border.y);
    float2 flow=flow0.xy + p.x*flow0.zw + p.y*flow1.xy + p.x*p.x*flow1.zw + p.y*p.y*flow2.xy + p.x*p.y*flow2.zw;
    float cap=clamp(size.y/160,2,14);
    float2 stepUV=flow*(.25*cap*rsqrt(cap*cap + dot(flow,flow)))/size;
    float3 image=ScreenLook(st*size).rgb;
    float2 radius=(st - pivotLight.xy)*size/min(size.x,size.y);
    float dist=length(radius);
    [branch] if (backgroundA.w>0 && dist>.12)
    {
        float k=backgroundA.w*smoothstep(.12,.61,dist);
        float2 v=k*min(size.x,size.y)*.006;
        float3 blur=readPixel(st*size+v)+readPixel(st*size-v)
            +readPixel(st*size+v*float2(1,-1))+readPixel(st*size+v*float2(-1,1));
        image=lerp(image,blur*.25,k*.78);
    }
    image *= 1-pivotLight.w*smoothstep(.18,.72,length(st-.5));
    image *= 1-pivotLight.z*smoothstep(.14,.38,dist);
    paper *= 1-.35*backgroundB.a*exp(-abs(edge)/max(1,size.y*.019));
    float3 visible=lerp(paper,image,saturate(edge+.5));
    [branch] if (dot(flow,flow)>.01)
    {
        float3 sum=visible*1.5;
        [unroll] for(int i=1;i<=4;i++)
            sum+=(framed(uv+i*stepUV,paper)+framed(uv-i*stepUV,paper))*(1.5-.2*i);
        // Preserve the screen treatment as the shutter opens and closes.
        visible=saturate(visible + sum/9.5 - (framed(uv,paper)*8.0+visible*1.5)/9.5);
    }
    return float4(visible,1);
}
