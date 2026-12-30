namespace BaiCut.Core.Tests;

public class MotionCardTests
{
    [Fact]
    public void StickerCrossesCanvasEdgesAndSkipsTheStaticMiddle()
    {
        var box=new FrameRect(500,200,260,100);
        var size=new CaptureSize(1280,720);
        var clip=new LayerClip(Guid.NewGuid(),LayerType.Photo,0,180000);
        var animation=new LayerMotion(StickerMotion.SlideTopLeft,Curve:ElementCurve.Smooth);
        Assert.Equal(StickerMotion.SlideBottomRight,animation.Departure());
        var first=animation.At(clip,0,size,box);
        Assert.True(first.Box.X+first.Box.Width<0 && first.Box.Y+first.Box.Height<0);
        var settled=animation.At(clip,45000,size,box);
        Assert.Equal(box,settled.Box);
        Assert.Equal(153000,settled.Next);
        Assert.True(animation.At(clip,177000,size,box).Box.X>size.Width);
        Assert.Throws<InvalidDataException>(()=>(animation with {ExitMs=6000}).Validate());
    }

    [Fact]
    public void HtmlIsEditableAndRoundTripsLiteralTextAndParameters()
    {
        var original = new MotionCard("02", "收藏到相册 <旅行>", "Bai & Cat", "Microsoft YaHei UI", 0x10203C, 0x125FC9, 0xFFFFFF, false);
        var html = original.ToHtml();
        Assert.Contains("&lt;旅行&gt;", html);
        Assert.Equal(original, MotionCard.Import(html));
        Assert.Equal("添加文件", MotionCard.Import("<section><em>05</em><h2>添加文件</h2><p>选中图片</p></section>").Title);
    }

    [Theory]
    [InlineData("<html><script>alert(1)</script><h2>ok</h2></html>")]
    [InlineData("<html><img src='file:///sample.png'/></html>")]
    [InlineData("<!DOCTYPE x [<!ENTITY x SYSTEM 'file:///sample.txt'>]><p>&x;</p>")]
    public void ALocalCardCannotBringScriptOrRemoteAssets(string markup)
    {
        Assert.Throws<InvalidDataException>(() => MotionCard.Import(markup));
    }

    [Fact]
    public void EditingACardReusesDecoderAndCuttingRetainsItsLocalClock()
    {
        var s = new EditSession(Guid.NewGuid(), 900000);
        var basis = s.Current;
        var card = new LayerClip(Guid.NewGuid(), LayerType.Motion, 90000, 450000, 0, 0, 30, 60, 75) { Card = new("01", "创建相册", "先添加图片") };
        Assert.True(s.SetLayer(card));
        Assert.True(s.Current.SamePlaybackAs(basis));
        var withCard = s.Current;
        Assert.True(s.RemoveRanges([new TimeSpan90(180000, 270000)]));
        Assert.Equal(2, s.Current.Layers.Count);
        Assert.Equal(180000, s.Current.Layers[1].Offset);
        Assert.Equal(card.Card, s.Current.Layers[1].Card);
        Assert.True(s.Undo());
        Assert.Same(withCard, s.Current);
    }

    [Fact]
    public void InvalidCardsCannotBeSaved()
    {
        var s = new EditSession(Guid.NewGuid(), 900000);
        Assert.Throws<InvalidDataException>(() => s.SetLayer(new(Guid.NewGuid(), LayerType.Motion, 0, 90000)));
        Assert.Throws<InvalidDataException>(() => new MotionCard("1", "", "").ToHtml());
    }
}
