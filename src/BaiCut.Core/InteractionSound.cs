namespace BaiCut.Core;

public enum MotionSoundVoice { Bass = 0, Soft = 1 }
public enum TypingVoice { Off, Laptop, Mechanical, Soft, Typewriter }
public enum ClickSoundVoice { Quiet = 0, Crisp = 1, Trackpad = 2 }

/// <summary>Per-project procedural interaction sound mix (independent of recorded source audio).</summary>
public readonly record struct InteractionSoundLook(
    bool MotionEnabled = false,
    bool ClickEnabled = false,
    MotionSoundVoice MotionVoice = MotionSoundVoice.Bass,
    ClickSoundVoice ClickVoice = ClickSoundVoice.Quiet,
    int MotionVolume = 55,
    int ClickVolume = 40)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Adaptive {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public TypingVoice Typing {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int TypingVolume {get;init;}
    public bool Enabled => (Typing!=TypingVoice.Off && TypingVolume>0) || (MotionEnabled && MotionVolume > 0) || (ClickEnabled && ClickVolume > 0);

    public void Validate()
    {
        if (!Enum.IsDefined(Typing)||TypingVolume is <0 or >100||!Enum.IsDefined(MotionVoice) || !Enum.IsDefined(ClickVoice) ||
            MotionVolume is < 0 or > 100 || ClickVolume is < 0 or > 100)
            throw new InvalidDataException("操作音效参数无效。");
    }
}
