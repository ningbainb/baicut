using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static int P100(JsonElement obj,string key,double fallback,int min=0,int max=100)=>
        (int)Math.Clamp(Math.Round(Number(obj,key,fallback)*100),min,max);
    private static bool MacFlag(JsonElement o,string key,bool fallback=false)=>Field(o,key).ValueKind switch
        {JsonValueKind.True=>true,JsonValueKind.False=>false,_=>fallback};

    private static ClipRotation? MacRotation(JsonElement value)
    {
        var r=Field(value,"mediaRotation");
        var rotation=new ClipRotation((int)Number(r,"quarterTurns"),Number(r,"adjustment"));
        return rotation==default?null:rotation;
    }

    private static InteractionSoundLook MacSounds(JsonElement audio)
    {
        var mix=Field(audio,"soundMix");
        return new(MacFlag(audio,"motionSounds"),MacFlag(audio,"clickSounds"),
            Value(mix,"motion")=="original"?MotionSoundVoice.Soft:MotionSoundVoice.Bass,
            Value(mix,"click") switch {"crisp"=>ClickSoundVoice.Crisp,"trackpad"=>ClickSoundVoice.Trackpad,_=>ClickSoundVoice.Quiet},
            P100(mix,"motionVolume",.55),P100(mix,"clickVolume",.4))
        {
            Adaptive=MacFlag(audio,"matchExportLoudness"),TypingVolume=P100(mix,"typingVolume",.45),
            Typing=!MacFlag(audio,"typingSounds")?TypingVoice.Off:Value(mix,"typing") switch
                {"laptop"=>TypingVoice.Laptop,"typewriter"=>TypingVoice.Typewriter,"felt"=>TypingVoice.Soft,_=>TypingVoice.Mechanical}
        };
    }
    private static double MacVolume(JsonElement general,JsonElement part,bool mic)
    {
        string volume=mic?"microphoneVolume":"systemVolume",muted=mic?"isMicrophoneMuted":"isSystemMuted";
        return MacFlag(part,muted,MacFlag(general,muted))?0:Math.Clamp(Number(part,volume,Number(general,volume,1)),0,1);
    }
    private static Dictionary<Guid,JsonElement> MacSegmentAudio(JsonElement timeline)
    {
        var found=new Dictionary<Guid,JsonElement>();
        var items=Field(timeline,"primarySegmentAudioOverrides");
        if(items.ValueKind==JsonValueKind.Object)
        {
            foreach(var entry in items.EnumerateObject())
                if(Guid.TryParse(entry.Name,out var id))found[id]=entry.Value;
        }
        else if(items.ValueKind==JsonValueKind.Array)
        {
            for(int i=0;i+1<items.GetArrayLength();i+=2)
                if(items[i].ValueKind==JsonValueKind.String&&items[i].TryGetGuid(out var id))found[id]=items[i+1];
        }
        return found;
    }

    private static FrameCrop? MacCrop(JsonElement crop,HashSet<string> notes)
    {
        if(crop.ValueKind!=JsonValueKind.Object)return null;
        double x=Number(crop,"x"),y=Number(crop,"y");
        var value=new FrameCrop(x,y,Math.Max(0,1-x-Number(crop,"width",1)),Math.Max(0,1-y-Number(crop,"height",1)));
        if(value.Left is >=0 and <=.85&&value.Top is >=0 and <=.85&&value.Right<=.85&&value.Bottom<=.85&&
           value.Left+value.Right<=.9&&value.Top+value.Bottom<=.9)return value;
        notes.Add(Ui("过小的裁切区域已保留完整画面。"));return null;
    }

    private static void MacTextureRanges(JsonElement timeline,List<EditClip> clips,long duration,HashSet<string> notes)
    {
        var ranges=new List<LensRange>();
        foreach(var effect in Items(timeline,"screenEffectClips").OrderBy(x=>Number(Field(x,"timing"),"startTime")))
        {
            var lens=Field(effect,"lens");var timing=Field(effect,"timing");
            long t=MacTicks(Number(timing,"startTime")),end=Math.Min(duration,t+MacTicks(Number(timing,"duration")));
            if(end<=t||!Enum.TryParse<LensMaterial>(Value(lens,"texture","none"),true,out var style)||
               !Enum.IsDefined(style)||style==LensMaterial.None){notes.Add(Ui("部分屏幕效果不含支持的镜头材质。"));continue;}
            if(ranges.Count>0&&ranges[^1].End>t){notes.Add(Ui("重叠滤镜保留先出现的区间。"));continue;}
            ranges.Add(new(t,end,new(style,P100(lens,"textureStrength",.55),P100(lens,"scanlineStrength",.5))));
        }
        if(ranges.Count==0)return;
        long at=0;
        for(int i=0,j=0;i<clips.Count;i++)
        {
            var cut=clips[i];var list=new List<LensRange>();
            while(j<ranges.Count&&ranges[j].End<=at)j++;
            for(int n=j;n<ranges.Count&&ranges[n].Start<at+cut.Length;n++)
                list.Add(ranges[n] with{Start=ranges[n].Start-at+cut.Start,End=ranges[n].End-at+cut.Start});
            if(list.Count>0)clips[i]=cut with{Textures=list.ToArray()};
            at+=cut.Length;
        }
        notes.Add(Ui("已迁移屏幕滤镜区间，边缘在区间内部渐变。"));
    }
    private static PortraitShape MacShape(string name)=>name switch
    {
        "横向" or "圆角矩形" or "horizontal"=>PortraitShape.Horizontal,
        "纵向" or "vertical"=>PortraitShape.Vertical,"圆形" or "circle"=>PortraitShape.Circle,
        "原始比例" or "original"=>PortraitShape.Original,_=>PortraitShape.Square
    };

    private static CameraStep[]? MacCameraMoves(IEnumerable<JsonElement> moves,JsonElement details,long start,long length,long offset)
    {
        var list=new List<CameraStep>();
        long Shift(long value)=>value-start+offset;
        long prev=-86400L*90000;
        bool full=MacFlag(details,"isFullscreen");
        CameraStep Base(long a,long b)=>new(Shift(a),Shift(b),50,50,100,0,100,PortraitShape.Original,true,0,0);
        long position=start;
        foreach(var move in moves)
        {
            var timing=Field(move,"timing");var target=Field(move,"target");
            long t=MacTicks(Number(timing,"startTime")),hold=MacTicks(Number(timing,"duration"));
            int enter=(int)Math.Clamp(Math.Round(Number(timing,"leadInDuration",.45)*1000),0,60000);
            int exit=(int)Math.Clamp(Math.Round(Number(timing,"returnDuration",.35)*1000),0,60000);
            long end=t+hold+exit*90L;
            if(end<=start||end<=t||t>=start+length)continue;
            if(t<prev&&list.Count>0)
            {
                if(list[^1].Start>=Shift(t))continue;
                list[^1]=list[^1] with{End=Shift(t),ReturnMs=0};
            }
            if(full&&t>position)list.Add(Base(position,t));
            var layout=Field(target,"layout");var pos=Field(target,"position");
            list.Add(new(Shift(t),Shift(end),P100(pos,"x",.86),P100(pos,"y",.82),P100(target,"size",.35,5),
                P100(target,"roundness",.5),P100(target,"opacity",1),MacShape(Value(layout,"shape")),
                Value(layout,"kind")=="fullscreen",enter,exit));
            prev=end;position=end;
        }
        if(full&&position<start+length)list.Add(Base(position,start+length));
        return list.Count==0?null:list.ToArray();
    }

    private static KeyboardHintLook MacKeyEdits(JsonElement timeline,JsonElement[] segments,List<EditClip> clips,
        Dictionary<Guid,KeyboardEvent[]> keys,long duration,HashSet<string> notes)
    {
        var style=Field(timeline,"keyboardHintStyle");
        var look=new KeyboardHintLook(MacFlag(timeline,"showsKeyboardHints"),P100(style,"scale",1,50,160),
            P100(style,"opacity",1),P100(style,"backgroundOpacity",.81));
        var edits=Field(timeline,"keyboardEdits");
        if(edits.ValueKind!=JsonValueKind.Object)return look;
        var raw=new List<KeyboardEvent>();var manual=new List<KeyboardWindow>();
        var flags=new Dictionary<long,(bool Hidden,bool Muted)>();
        long at=0;
        for(int i=0;i<clips.Count;i++)
        {
            var clip=clips[i];string id=Value(segments[i],"id");
            var overrides=Field(Field(edits,"segments"),id);
            var parts=Field(edits,"parts");
            if(keys.TryGetValue(clip.SourceId,out var events))
            {
                foreach(var k in events)
                {
                    if(k.Tick<clip.Start||k.Tick>=clip.Start+clip.Length)continue;
                    var change=Field(overrides,((long)Math.Round(k.Tick*100d/9)).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    if(MacFlag(change,"removed")||Value(change,"timingGroup")!="")continue;
                    flags[k.Tick-clip.Start+at]=(MacFlag(change,"hidden"),MacFlag(change,"muted"));
                    raw.Add(new(k.Tick-clip.Start+at,k.Activity));
                }
            }
            foreach(var section in Items(parts,id))
            {
                var edit=Field(section,"edit");
                if(MacFlag(edit,"removed")||!TryKey(Value(section,"activity"),out var action))continue;
                long a=Math.Max(0,MacTicks(Number(section,"start"))-clip.Start),b=Math.Min(clip.Length,MacTicks(Number(section,"end"))-clip.Start);
                if(b>a)manual.Add(new(at+a,at+b,action){Hidden=MacFlag(edit,"hidden"),Muted=MacFlag(edit,"muted")});
            }
            at+=clip.Length;
        }
        var all=KeyboardHintTrack.BuildWindows(raw,duration);
        for(int i=0;i<all.Count;i++)if(flags.TryGetValue(all[i].Start,out var f))all[i]=all[i] with{Hidden=f.Hidden,Muted=f.Muted};
        if(manual.Count>0)
        {
            all.AddRange(manual);
            var sorted=all.OrderBy(x=>x.Start).ToArray();all.Clear();
            foreach(var item in sorted)
            {
                if(all.Count>0&&all[^1].End>item.Start)
                {
                    var previous=all[^1];
                    if(previous.Start==item.Start)all.RemoveAt(all.Count-1);
                    else all[^1]=previous with{End=item.Start};
                }
                all.Add(item);
            }
        }
        if(all.Count>10000){notes.Add(Ui("按键剪辑超过一万段，沿用原始按键提示。"));return look;}
        return look with{Edits=all};
    }

    private static bool TryKey(string name,out KeyboardActivity action)=>
        Enum.TryParse(name,true,out action)&&Enum.IsDefined(action)&&!string.IsNullOrEmpty(name)&&!char.IsDigit(name[0]);

    private static MotionCard? MacTitle(JsonElement clip,string folder,HashSet<string> notes)
    {
        if(Math.Abs(Number(clip,"playbackRate",1)-1)>.00001)notes.Add(Ui("部分动效沿用原始播放速度。"));
        string preset=Value(clip,"titleSceneID");
        if(TitleCatalog.Find(preset)!=null)return TitlePackage.FromMac(clip,default).Card;
        string path=Value(clip,"sourcePath");
        if(Path.GetExtension(path).ToLowerInvariant() is not (".html" or ".htm" or ".dmhtml"))return null;
        var file=PackageFile(folder,path,".html",".htm",".dmhtml");
        if(new FileInfo(file).Length>262144)return null;
        try{return MotionCard.Import(File.ReadAllText(file),Field(clip,"properties"));}
        catch(InvalidDataException){return null;}
    }
}
