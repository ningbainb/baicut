namespace BaiCut.Core;

public enum MotionSoundVoice { Bass = 0, Soft = 1 }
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
    public bool Enabled => (MotionEnabled && MotionVolume > 0) || (ClickEnabled && ClickVolume > 0);

    public void Validate()
    {
        if (!Enum.IsDefined(MotionVoice) || !Enum.IsDefined(ClickVoice) ||
            MotionVolume is < 0 or > 100 || ClickVolume is < 0 or > 100)
            throw new InvalidDataException("操作音效参数无效。");
    }
}
