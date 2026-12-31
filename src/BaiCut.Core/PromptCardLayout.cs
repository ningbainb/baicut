namespace BaiCut.Core;

// DogSC v0.4.5 StudioPrompter. Keep the text and chrome in logical units.
// The independently positioned Windows reading card uses the memo width.
public readonly record struct PromptCardLayout(int Width,int LineHeight,int Rows,int Columns)
{
    public int Height => 26 + Rows * LineHeight + 10;
    public int WithNotice => Height + 19;
    public static PromptCardLayout Measure(int sheetWidth,int font,int rows)
    {
        int width = Math.Clamp(sheetWidth,290,544);
        font = Math.Clamp(font,16,40);
        return new(width,(int)Math.Ceiling(font * 1.32), Math.Clamp(rows,1,3),
            Math.Clamp((width-36)/font,5,20));
    }
}
