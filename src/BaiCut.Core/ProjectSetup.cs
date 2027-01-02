namespace BaiCut.Core;

// Metadata for a project with no timeline yet. The decoder never sees an
// empty EditSession. The first imported source starts clean undo history.
public readonly record struct ProjectSetup(int Aspect,int FrameRate)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Width {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Height {get;init;}
    public void Validate()
    {
        if(Aspect is <0 or >8||Width is <0 or >16384||Height is <0 or >16384||
           Aspect==8&&(Width==0||Height==0||Width/(double)Height is <.1 or >10)||FrameRate is not (30 or 60))
            throw new InvalidDataException("请选择支持的画布比例与帧率。");
    }
    public EditSession Begin(Guid source,long duration,PointerLook? pointer,IEnumerable<EditorMark>? marks=null)
    {
        Validate();
        return new(new Dictionary<Guid,long>{{source,duration}},
            [new EditClip(Guid.NewGuid(),source,0,duration){Pointer=pointer}],new(Aspect,0,0){RatioWidth=Width,RatioHeight=Height},marks:marks);
    }
}
