using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Desktop;

// One hand-off to the camera setup dialog. No microphone authorization is
// persisted, and opening the dialog never starts recording automatically.
internal sealed record StudioRequest(bool Audio=false,bool Mirror=false,bool Beauty=false,string Title="",
    string? Input=null,string? Camera=null,bool FullHd=false,CaptureCodec Codec=CaptureCodec.H264,bool Phone=false)
{
    internal const string Variable="BAICUT_STUDIO_REQUEST";
    internal string Encode()=>JsonSerializer.Serialize(this,JsonSerializerOptions.Web);
    internal static StudioRequest Take()
    {
        var raw=Environment.GetEnvironmentVariable(Variable);
        Environment.SetEnvironmentVariable(Variable,null);
        if(raw is not {Length:>0 and <8192})return new();
        try
        {
            var options=JsonSerializer.Deserialize<StudioRequest>(raw,JsonSerializerOptions.Web)??new();
            return options with {Title=TakeTitle.Clean(options.Title)};
        }
        catch(JsonException){return new();}
    }
}
