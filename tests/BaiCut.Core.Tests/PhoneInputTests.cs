using BaiCut.Core;

namespace BaiCut.Core.Tests;

public class PhoneInputTests
{
    [Theory]
    [InlineData("PhoneExperienceHost","手机连接")]
    [InlineData("YourPhone.exe","手机连接")]
    [InlineData("SCRCPY.exe","安卓 USB")]
    [InlineData("AirServer","AirPlay")]
    [InlineData("Reflector 4","AirPlay")]
    [InlineData("WirelessDisplay","无线显示器")]
    [InlineData("scrcpy-help",null)]
    [InlineData("chrome",null)]
    [InlineData("",null)]
    public void SuggestKnownMirrorsWithoutMatchingUnrelatedWindowTitles(string executable,string? expected) =>
        Assert.Equal(expected,PhoneInput.Receiver(executable));

    [Fact]
    public void AppleReceiverUsesTheProcessAndSkipsItsOwnControlWindow()
    {
        Assert.Equal("AirPlay",PhoneInput.Receiver("uxplay-windows.exe"));
        Assert.True(PhoneInput.AppleMirror("uxplay-windows","AirPlay Video Stream"));
        Assert.False(PhoneInput.AppleMirror("uxplay-windows","uxplay-windows"));
        Assert.False(PhoneInput.AppleMirror("editor","AirPlay Video Stream"));
        Assert.True(PhoneInput.AppleMirror("uxplay","BaiCut"));
    }

    [Fact]
    public void SelectingAMirrorDoesNotExpandSoundOrCaptureScope()
    {
        var off=PhoneInput.Sound(false,false);
        var on=PhoneInput.Sound(true,false);
        var voice=PhoneInput.Sound(false,true);
        Assert.False(off.System || off.Microphone);
        Assert.True(on.System && on.OnlyApplication && !on.Microphone);
        Assert.True(voice.Microphone && !voice.System);
        Assert.True(PhoneInput.Sound(true,true).OnlyApplication);
    }

    [Fact]
    public void VideoCopiesStayInsideTheProjectWithoutClobberingDuplicateNames()
    {
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("_CON.MOV",PhoneInput.VideoLeaf(@"..\DCIM\CON.MOV",used));
        Assert.Equal("_con-2.mov",PhoneInput.VideoLeaf("folder/_con.mov",used));
        Assert.Equal("手机_片段.mp4",PhoneInput.VideoLeaf("手机:片段.mp4",used));
        Assert.Equal("视频.mp4",PhoneInput.VideoLeaf("....mp4",used));
        Assert.Throws<ArgumentException>(()=>PhoneInput.VideoLeaf("clip.mov.exe",used));
    }

    [Fact]
    public void AndroidUsbIgnoresWirelessTransportsEmulatorsAndAdbNoise()
    {
        var rows=PhoneInput.UsbDevices("""
            * daemon started successfully
            List of devices attached
            abc123    device usb:1-2 product:example model:Pixel_9_Pro transport_id:1
            def762    unauthorized usb:1-3 transport_id:2
            zz99      offline transport_id:5
            emulator-5554 device model:virtual
            adb-lan-demo._adb-tls-connect._tcp device model:OTHER
            192.168.0.5:5555 device model:lan
            --option device
            abc123 device model:duplicate
            """);
        Assert.Equal(3,rows.Length);
        Assert.Equal("Pixel 9 Pro",rows[0].Model);
        Assert.True(rows[0].Ready);
        Assert.Equal("unauthorized",rows[1].State);
        Assert.Equal("offline",rows[2].State);
        Assert.DoesNotContain("def762",rows[1].Model);
    }

    [Fact]
    public void OnlyExplicitAudioAndOneUsbTargetAreForwarded()
    {
        var choice=PhoneInput.UsbArguments("abc123",false,60);
        Assert.Contains("--serial=abc123",choice);
        Assert.Contains("--no-control",choice);
        Assert.Contains("--no-audio",choice);
        Assert.Contains("--window-borderless",choice);
        Assert.DoesNotContain(choice,v=>v.StartsWith("--record"));
        Assert.DoesNotContain("--no-audio",PhoneInput.UsbArguments("abc123",true,30));
        Assert.Throws<ArgumentException>(()=>PhoneInput.UsbArguments("10.0.0.2:5555",false,60));
        Assert.Throws<ArgumentException>(()=>PhoneInput.UsbArguments("--bad",false,60));
    }

    [Fact]
    public void PreviewPreservesPortraitAndLandscapeAspect()
    {
        Assert.Equal(new FrameRect(130,0,90,160),PhoneInput.Fit(350,160,1080,1920));
        Assert.Equal(new FrameRect(0,5,320,180),PhoneInput.Fit(320,190,1920,1080));
        Assert.Equal(default,PhoneInput.Fit(320,190,0,1080));
    }
}
