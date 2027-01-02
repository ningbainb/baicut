using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly List<Action> _chromeLabels=[];

    // Called once during construction, before attaching the user's content.
    // Record only permanent controls. No per-frame tree walk, property hooks
    // or refresh of the media pipeline, and never translate editable text.
    private void RememberLabels()
    {
        var seen=new HashSet<FrameworkElement>();
        void Bind(string? original,Action<string> apply)
        {
            if(!string.IsNullOrEmpty(original)&&original.Any(ch=>ch is >= '\u4e00' and <= '\u9fff'))
                _chromeLabels.Add(()=>apply(Ui(original)));
        }
        void Walk(FrameworkElement? item)
        {
            if(item==null||!seen.Add(item)||item==_title||item==_status||item==_conversation||item==_timeline||item==_laneLabels)return;
            Bind(AutomationProperties.GetName(item),v=>AutomationProperties.SetName(item,v));
            if(ToolTipService.GetToolTip(item) is string tip)Bind(tip,v=>ToolTipService.SetToolTip(item,v));
            switch(item)
            {
                case TextBlock t: Bind(t.Text,s=>t.Text=s); break;
                case TextBox t: Bind(t.PlaceholderText,s=>t.PlaceholderText=s);break;
                case ContentControl c when c.Content is string label: Bind(label,s=>c.Content=s); break;
                case ContentControl c: Walk(c.Content as FrameworkElement); break;
                case Border b: Walk(b.Child as FrameworkElement); break;
                case Panel p: foreach(var e in p.Children)Walk(e as FrameworkElement);break;
                case Viewbox box: Walk(box.Child as FrameworkElement);break;
            }
        }
        Walk(_root);
        Walk(_chatPanel);
        Walk(_transcript);
    }

    private void SwitchLanguage()
    {
        if(_closed)return;
        bool saved=UiText.Switch();
        RefreshLanguage();
        if(!saved)Notify(Ui("当前设置生效，但无法写入本机。"));
    }

    internal void RefreshLanguage()
    {
        if(_closed||_studioOnly)return;
        foreach(var apply in _chromeLabels)apply();
        if(_session==null&&!EmptyProject)_name=Ui("新建剪辑");
        _artPosters.Clear();
        if(_compareKey!=null)_compareKey.Content=Copy(Ui("对比"),11,_compareOriginal?AccentBlue:Sub,600);
        _railReady=false;
        _indexedSide=null;
        _indexed=null;
        QualityButtons();
        UpdateComposerButtons();
        UpdateEditor();
        Labels();
        if(_catalogWindow!=null)
        {
            BuildLibraryHeader(_catalogWindow);
            RefreshCatalog();
        }
    }
}
