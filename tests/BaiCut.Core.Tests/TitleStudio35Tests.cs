using BaiCut.Core;
using System.Text;

namespace BaiCut.Core.Tests;

public sealed class TitleStudio35Tests
{
    [Fact]
    public void AllCatalogEntriesCanBeAnimatedRemixedAndExchanged()
    {
        Assert.Equal(32,TitleCatalog.Titles.Count);
        Assert.Equal(119,TitleCatalog.Stickers.Count);
        Assert.Equal(27,TitleCatalog.Stickers.Count(p=>p.Id.StartsWith("ink.",StringComparison.Ordinal)));
        Assert.NotEqual(TitleCatalog.Find("ink.arrow.sketch")!.Create().Art!.Layers[0].Pen,
            TitleCatalog.Find("ink.arrow.gloss")!.Create().Art!.Layers[0].Pen);
        Assert.True(TitleCatalog.Stickers.Count(x=>x.Animated)>=27);
        var ids=new HashSet<string>();
        foreach(var preset in TitleCatalog.Titles.Concat(TitleCatalog.Stickers))
        {
            Assert.True(ids.Add(preset.Id));
            var card=preset.Create();
            card.Validate();
            var art=card.Art!;
            Assert.NotEmpty(art.Layers);
            Assert.Contains(art.Layers,l=>l.Pose(art.Poster,art.Seconds).Alpha>.01);
            var doc=TitlePackage.From(card);
            var bytes=doc.Encode();
            var copy=TitlePackage.Decode(bytes);
            var restored=Assert.Single(copy.Parts);
            Assert.Equal(art.Layers.ToArray(),restored.Card.Art!.Layers.ToArray());
            Assert.Equal(doc.Name,copy.Name);
            var html=card.ToHtml();
            Assert.DoesNotContain("<script",html);
            Assert.Equal(art.Layers.ToArray(),MotionCard.Import(html).Art!.Layers.ToArray());
        }
    }

    [Fact]
    public void SceneAudioSurvivesSplittingAndAnonymousTypingDoesNotNeedKeyNames()
    {
        var edit=new EditSession(Guid.NewGuid(),6*90000);
        var doc=TitlePackage.From(TitleCatalog.Find("typewriter")!.Create());
        edit.Place(doc,9000);
        var mix=InteractionSoundSynth.CollectCues(edit.Current,_=>null,_=>null);
        Assert.True(mix.Count>3);
        var muted=edit.Current.Layers[0];
        var card=muted.Card!;
        var before=edit.Current;
        edit.SetLayer(muted with{Card=card with{Art=card.Art! with{Volume=0}}});
        Assert.False(edit.Current.SameAudioAs(before));
        Assert.Empty(InteractionSoundSynth.CollectCues(edit.Current,_=>null,_=>null));
        edit.SetSounds(new(){Typing=TypingVoice.Mechanical,TypingVolume=52});
        var events=new KeyboardEvent[]{new(0,KeyboardActivity.Typing),new(8100,KeyboardActivity.Typing),new(9000,KeyboardActivity.Copy)};
        var taps=InteractionSoundSynth.CollectCues(edit.Current,_=>null,_=>null,_=>events);
        Assert.Equal(2,taps.Count);
        Assert.NotNull(InteractionSoundSynth.RenderWav(90000,taps,edit.Current.Sounds));
        Assert.DoesNotContain("Ctrl",KeyboardHintTrack.Labels(KeyboardActivity.Typing).Modifiers);
        Assert.Single(KeyboardHintTrack.BuildWindows(events[..2],90000));
    }

    [Fact]
    public void MacStickerDesignAndStringPropertyStayEditable()
    {
        var shape=System.Text.Json.JsonSerializer.SerializeToElement(new{width=.3,position=new{x=.42,y=.39},
            timing=new{startTime=.125,duration=2},design=new{symbol="ink.arrow",ink="#CC4411",
                motion=new{style="gloss",bend=-.21,delay=.27,duration=.91,stroke=14}}});
        var part=TitlePackage.MacSticker(shape)!;
        Assert.Equal(30,part.Scale);Assert.Equal(42,part.Left);
        var arrow=part.Card.Art!.Layers[0];
        Assert.Equal(0xcc4411u,arrow.Color);Assert.Equal(.27,arrow.Delay);Assert.Equal(-.21,arrow.Bend);
        var clip=System.Text.Json.JsonSerializer.SerializeToElement(new{titleSceneID="opening",timing=new{startTime=1,duration=3},
            properties=new Dictionary<string,object>{{"片名",new{@string=new{_0="片头"}}}}});
        Assert.Equal("片头",TitlePackage.FromMac(clip,default).Card.Title);
    }

    [Fact]
    public void NamedTemplatesAreIndependentAndPlaceAsOneTransaction()
    {
        var a=TitleCatalog.Titles.Single(p=>p.Id=="opening").Create();
        var changed=a.Retitle("第一章");
        Assert.NotEqual(changed.Title,a.Title);
        Assert.Contains(changed.Art!.Layers,n=>n.Text=="第一章");
        Assert.DoesNotContain(a.Art!.Layers,n=>n.Text=="第一章");
        var first=TitlePackage.From(changed).Parts[0];
        var book=new TitlePackage("测试", [first,first with {Start=90000,Scale=50,Top=85}]);
        var edit=new EditSession(Guid.NewGuid(),900000);
        var added=edit.Place(TitlePackage.Decode(book.Encode()),180000);
        Assert.Equal(2,added.Length);
        Assert.Equal(270000,edit.Current.Layers[1].Start);
        var before=edit.Current;
        Assert.True(edit.SplitLayer(added[0],307000,out var right));
        var other=edit.Current.Layers.Single(x=>x.Id==right);
        Assert.Equal(127000,other.Offset);
        Assert.Equal(added[0],other.MediaId);
        Assert.Single(edit.Current.Clips);
        Assert.True(edit.Undo());Assert.Same(before,edit.Current);
        Assert.True(edit.Undo());
        Assert.Empty(edit.Current.Layers);
        var tamper=book.Encode();
        tamper[^4]^=1;
        Assert.Throws<InvalidDataException>(()=>TitlePackage.Decode(tamper));
    }

    [Fact]
    public void DogMotionMetadataIsReadAsDataAndNeverAsCode()
    {
        const string source="""
            <!doctype html><html><head><meta charset="utf-8"><meta name="dogsc-duration" content="4.8">
            <script type="application/json" id="dogsc-params">{"标题":"第一章","主色":"#27c"}</script>
            <style>.hero{left:42%;top:26%;color:var(--主色);font-weight:600;animation:slide 420ms ease 90ms}</style>
            </head><body><h1 class="hero" data-param="标题">sample</h1><p data-split="chars">Ready</p></body></html>
            """;
        var card=MotionCard.Import(source);
        Assert.Equal(4.8,card.Art!.Seconds);
        var n=card.Art.Layers[0];
        Assert.Equal("第一章",n.Text);Assert.Equal(0x2277ccu,n.Color);
        Assert.Equal(.42,n.X);Assert.Equal(.09,n.Delay);Assert.Equal(.42,n.Enter);
        Assert.Equal(TitleEntrance.Slide,n.Entrance);
        Assert.Equal(TitleEntrance.Type,card.Art.Layers[1].Entrance);
        Assert.Throws<InvalidDataException>(()=>MotionCard.Import(source.Replace("application/json","text/javascript")));
        Assert.Throws<InvalidDataException>(()=>MotionCard.Import(source.Replace(".hero{","@import 'test';.hero{")));
        Assert.Throws<InvalidDataException>(()=>MotionCard.Import(source.Replace("#27c","url(example)")));
    }

    [Fact]
    public void DeclarativeHtmlSupportsMultipleElementsAndRejectsExternalResources()
    {
        var card=MotionCard.Import("<section data-baicut='scene'><h1 style='left:40%;color:#224466'>Hello</h1><p>World</p></section>");
        Assert.Equal(2,card.Art!.Layers.Count);
        Assert.Equal(0x224466u,card.Art.Layers[0].Color);
        Assert.Equal(.4,card.Art.Layers[0].X);
        foreach(string invalid in new[]{"<iframe/>","<script/>","<img src='http://example.org'/>","<p onload='x'>Hi</p>","<p style='background:url(test)'>Hi</p>"})
            Assert.Throws<InvalidDataException>(()=>MotionCard.Import("<section data-baicut='scene'><h1>A</h1>"+invalid+"</section>"));
        var arrow=TitleCatalog.Stickers.First().Create().Art!.Layers[0];
        Assert.Throws<InvalidDataException>(()=>(arrow with{Bend=double.NaN}).Validate());
    }
}
