global using static BaiCut.Desktop.UiText;
using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using System.Text.Json;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

// Translate known UI literals only. Never search/replace project data, typed
// text, user media names, clipboard contents, shortcuts or protocol values.
internal static class UiText
{
    private static volatile bool _english;
    [ThreadStatic] private static bool _originals;
    private static string SettingsPath=>Path.Combine(AppStorage.Home,"language.txt");
    internal static bool English=>_english&&!_originals;
    internal static string LanguageLabel=>English?"简体中文":"English";
    private static class Words
    {
        internal static readonly FrozenDictionary<string,string> En=Load();
        private static FrozenDictionary<string,string> Load()
        {
            using var stream=typeof(UiText).Assembly.GetManifestResourceStream("BaiCut.English.json")!;
            return JsonSerializer.Deserialize<Dictionary<string,string>>(stream)!.ToFrozenDictionary(StringComparer.Ordinal);
        }
    }

    internal static string Ui(string source)=>English&&Words.En.TryGetValue(source,out var result)?result:source;
    internal static string UiF(FormattableString text)=>
        string.Format(System.Globalization.CultureInfo.CurrentCulture,Ui(text.Format),text.GetArguments());

    // A static lambda for each set of picker items. Cache once per language.
    private static class Tables<T> where T:class
    {
        internal static readonly ConditionalWeakTable<Func<T>,T> Zh=new(),En=new();
    }
    internal static T UiOptions<T>(Func<T> build) where T:class =>
        (English?Tables<T>.En:Tables<T>.Zh).GetValue(build,static key=>key());

    internal static bool Reload()
    {
        if(Program.Inspect!=null)return false;
        try
        {
            var info=new FileInfo(SettingsPath);
            if(info is {Exists:true,Length:<=16}&&!info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                string text=File.ReadAllText(info.FullName).Trim();
                if(text is "en" or "zh"&&_english!=(text=="en")){_english=text=="en";return true;}
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    internal static bool Switch()
    {
        _english=!_english;
        if(Program.Inspect!=null)return true;
        string file=SettingsPath,temp=file+"."+Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(temp,_english?"en":"zh");
            File.Move(temp,file,true);
            return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            return false;
        }
    }

    internal static EditorWindow CreateEditor()
    {
        // Construct the permanent controls with unambiguous source labels.
        // The editor remembers these labels before opening any user media.
        EditorWindow editor;
        _originals=true;
        try {editor=new EditorWindow();}
        finally {_originals=false;}
        if(English)editor.RefreshLanguage();
        return editor;
    }
}
