using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using static Microsoft.UI.Xaml.HorizontalAlignment;

namespace BaiCut.Desktop;

// One native, on-demand window. The recorder and editor keep their own task guards.
internal sealed partial class UpdateWindow : Window
{
    private enum Page { Feedback, Preview, History, Detail, Update }
    private static UpdateWindow? _active;
    internal static bool IsOpen=>_active!=null;
    private readonly Window _owner;
    private readonly Func<string?> _block;
    private readonly CancellationTokenSource _stop=new();
    private bool _closed,_dark,_compact;
    private Page _page;
    private Grid _surface=null!;
    private StackPanel _body=null!;
    private TextBlock _hint=null!;
    private ScrollViewer _scroll=null!;
    private int _pad=>_compact?18:32;

    internal static void Open(Window owner,bool dark,Func<string?> block)=>Show(owner,dark,block,Page.Update,null);
    internal static void Feedback(Window owner,bool dark,Func<string?> block,FeedbackContext context)
        =>Show(owner,dark,block,Page.Feedback,context);

    private static void Show(Window owner,bool dark,Func<string?> block,Page page,FeedbackContext? context)
    {
        if(_active!=null)
        {
            if(_active._sending){_active.Activate();return;}
            if(context!=null)_active.UseContext(context);
            _active.Navigate(page);
            _active.Activate();
            return;
        }
        var view=_active=new UpdateWindow(owner,dark,block);
        view.UseContext(context??new FeedbackContext("other"));
        view.Navigate(page);
        view.Activate();
    }

    private UpdateWindow(Window owner,bool dark,Func<string?> block)
    {
        _owner=owner;
        _dark=dark;
        _block=block;
        Title=Ui("BaiCut · 反馈与更新");
        BaiCutBrand.Apply(this);
        var screen=Native.WorkArea(WinRT.Interop.WindowNative.GetWindowHandle(owner));
        var dpi=Native.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this))/96d;
        int width=Math.Min(screen.Width,(int)(896*dpi)),height=Math.Min(screen.Height,(int)(692*dpi));
        _compact=width/dpi<710;
        AppWindow.MoveAndResize(new RectInt32(Program.Inspect==null?screen.Left+(screen.Width-width)/2:-5200,
            Program.Inspect==null?screen.Top+(screen.Height-height)/2:-3200,width,height));
        if(AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth=(int)(380*dpi);p.PreferredMinimumHeight=(int)(440*dpi);
        }
        _owner.Closed+=OwnerClosed;
        Closed+=(_,_)=>{
            _closed=true;
            _owner.Closed-=OwnerClosed;
            if(_active==this)_active=null;
            _stop.Cancel();
            _stop.Dispose();
        };
    }

    private void OwnerClosed(object sender,WindowEventArgs args)=>Close();

    private static SolidColorBrush Brush(uint value)=>new(Color.FromArgb(255,(byte)(value>>16),(byte)(value>>8),(byte)value));
    private SolidColorBrush Paper=>Brush(_dark?InterfaceStyle.DarkSheet:InterfaceStyle.Surface);
    private SolidColorBrush Well=>Brush(_dark?InterfaceStyle.DarkWell:0xF5F5F6u);
    private SolidColorBrush Line=>Brush(_dark?InterfaceStyle.DarkHairline:InterfaceStyle.Hairline);
    private SolidColorBrush Ink=>Brush(_dark?InterfaceStyle.DarkTitle:InterfaceStyle.Title);
    private SolidColorBrush Dim=>Brush(_dark?InterfaceStyle.DarkSecondary:InterfaceStyle.Secondary);
    private SolidColorBrush Blue=>Brush(_dark?InterfaceStyle.DarkAction:InterfaceStyle.Action);
    private SolidColorBrush Amber=>Brush(_dark?0xffc290u:0x995114u);
    private TextBlock Text(string value,double size=14,bool bold=false,SolidColorBrush? color=null)=>new(){
        Text=value,FontSize=size,FontFamily=InterfaceStyle.TextFace,FontWeight=bold?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal,
        Foreground=color??Ink,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center
    };
    private static StackPanel Stack(double gap=8,bool horizontal=false)=>new(){
        Spacing=gap,Orientation=horizontal?Orientation.Horizontal:Orientation.Vertical,VerticalAlignment=VerticalAlignment.Center};
    private static T Place<T>(Grid root,T child,int col=0,int row=0) where T:FrameworkElement
    {
        Grid.SetColumn(child,col);Grid.SetRow(child,row);root.Children.Add(child);return child;
    }
    private static Grid Pair(UIElement first,UIElement last,double gap=12)
    {
        var g=new Grid{ColumnSpacing=gap};
        g.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        g.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Place(g,(FrameworkElement)first); Place(g,(FrameworkElement)last,1);return g;
    }
    private static Grid Rows(params int[] parts)
    {
        var g=new Grid();
        foreach(int n in parts)g.RowDefinitions.Add(new(){Height=n==0?GridLength.Auto:new(n,GridUnitType.Star)});
        return g;
    }
    private Border Card(UIElement content,bool pale=false,double pad=16)=>new(){
        Background=pale?Well:Paper,BorderBrush=Line,BorderThickness=new(1),CornerRadius=new(13),
        Padding=new(pad),Child=content};
    private static FontIcon Icon(string glyph,SolidColorBrush color,int size=16)=>new(){
        Glyph=glyph,FontSize=size,Foreground=color,FontFamily=InterfaceStyle.Symbols};
    private Button Button(string name,Action click,bool primary=false,bool link=false,string? glyph=null)
    {
        var fg=primary?Paper:link?Blue:Ink;
        var items=Stack(7,true);
        if(glyph!=null)items.Children.Add(Icon(glyph,fg,15));
        var label=Text(name,13,primary,fg);
        items.Children.Add(label);
        var b=new Button{CornerRadius=new(9),Content=items,MinHeight=link?30:38,VerticalAlignment=VerticalAlignment.Center,
            Background=primary?Ink:link?null:Paper,Foreground=fg,BorderBrush=primary?Ink:Line,
            BorderThickness=new(link?0:1),Padding=link?new(5,3,5,3):new(15,7,15,7)};
        if(primary)
        {
            b.Resources["ButtonBackgroundPointerOver"]=Brush(_dark?0xdbdde2u:0x32343au);
            b.Resources["ButtonBackgroundPressed"]=Brush(_dark?0xc7c9cfu:0x40434au);
        }
        AutomationProperties.SetName(b,name);
        b.Click+=(_,_)=>click();return b;
    }
    private ToggleSwitch Toggle(string name,bool value,Action<bool> change)
    {
        var toggle=new ToggleSwitch{OnContent="",OffContent="",IsOn=value,MinWidth=0,Width=48,
            HorizontalAlignment=Right,VerticalAlignment=VerticalAlignment.Center,Padding=new(0)};
        AutomationProperties.SetName(toggle,name);
        toggle.Toggled+=(_,_)=>change(toggle.IsOn);
        return toggle;
    }
    private UIElement Segments(string[] names,int index,Action<int> pick)
    {
        var row=Stack(3,true);
        for(int n=0;n<names.Length;n++)
        {
            int i=n;
            var b=Button(names[n],()=>{if(i!=index)pick(i);});
            b.Background=i==index?Paper:null;b.BorderThickness=new(i==index?1:0);
            b.Padding=new Thickness(_compact?10:18,4,_compact?10:18,4);
            b.MinHeight=30;b.CornerRadius=new(7);
            b.Content=Text(names[i],13,i==index,i==index?Ink:Dim);
            AutomationProperties.SetItemStatus(b,i==index?Ui("已选中"):Ui("未选中"));
            row.Children.Add(b);
        }
        return new Border{Background=Brush(_dark?0x35383eu:0xeaecefu),Padding=new(3),CornerRadius=new(10),Child=row,HorizontalAlignment=Left};
    }

    private Border Rail()
    {
        var layout=Rows(0,1,0);
        var brand=Stack(11,true);
        brand.Children.Add(BaiCutBrand.Logo(_compact?30:46));
        var words=Stack(0);
        words.Children.Add(Text("BaiCut",_compact?18:22,true));
        if(!_compact)words.Children.Add(Text("Windows · x64",12,false,Dim));
        brand.Children.Add(words);brand.Margin=new Thickness(7,0,7,_compact?6:25);
        var theme=Button(_dark?Ui("浅色"):Ui("深色"),()=>{_dark=!_dark;Draw();},link:true,glyph:_dark?"\uE706":"\uE708");
        Place<FrameworkElement>(layout,_compact?Pair(brand,theme):brand);
        var nav=Stack(4,_compact);nav.VerticalAlignment=VerticalAlignment.Top;
        void Item(Page page,string name,string symbol,uint tint)
        {
            bool selected=_page==page||page==Page.Feedback&&_page==Page.Preview||page==Page.History&&_page==Page.Detail;
            var b=Button(name,()=>Navigate(page));
            if(selected)
            {
                b.Background=Brush(_dark?InterfaceStyle.DarkFill:InterfaceStyle.Action);
                b.Resources["ButtonBackgroundPointerOver"]=Brush(InterfaceStyle.Focus);
                b.Resources["ButtonBackgroundPressed"]=Brush(0x0A498F);
            }
            else b.Background=null;
            b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=Left;b.Padding=new(_compact?9:11,6,_compact?9:11,6);
            b.MinHeight=_compact?33:40;b.BorderThickness=new(0);
            var row=Stack(10,true);
            row.VerticalAlignment=VerticalAlignment.Center;
            if(!_compact)row.Children.Add(new Border{Width=22,Height=22,CornerRadius=new(6),Background=selected?null:Brush(tint),
                Child=Icon(symbol,Brush(0xffffff),14)});
            row.Children.Add(Text(name,_compact?13:14,selected,selected?Brush(0xffffff):Ink));
            if(!_compact&&page==Page.History&&_tickets.Count!=0)row.Children.Add(Text(_tickets.Count.ToString(),12,false,selected?Brush(0xffffff):Dim));
            b.Content=row;
            nav.Children.Add(b);
        }
        Item(Page.Feedback,Ui("问题反馈"),"\uE939",InterfaceStyle.Action);
        Item(Page.History,Ui("我的反馈"),"\uE715",0x6865db);
        Item(Page.Update,Ui("软件更新"),"\uE895",0x62788c);
        Place(layout,nav,0,1);
        if(!_compact)
        {
            var foot=Stack(8);foot.Children.Add(new Border{Height=1,Background=Line});
            foot.Children.Add(Pair(Text("Alpha "+AppUpdates.Current.Split('.').Last(),12,false,Dim),theme));
            Place(layout,foot,0,2);
        }
        return new Border{Child=layout,Background=Brush(_dark?0x27292eu:0xf3f4f7u),BorderBrush=Line,
            BorderThickness=_compact?new(0,0,0,1):new(0,0,1,0),Padding=_compact?new(14,9,14,8):new(13,26,13,15)};
    }

    private void Navigate(Page page)
    {
        if(_closed)return;
        if(_page!=page)_confirmForget=false;
        if(page==Page.History)
        {
            _selected=null;
            if(!_loadedTickets&&!_refreshing&&!_sending)_=LoadTickets();
        }
        _page=page;Draw();
        if(page==Page.Update&&!_checked&&!_busy)_=RunUpdate();
    }

    private void Draw()
    {
        if(_closed)return;
        var root=_surface=new Grid{Background=Paper,RequestedTheme=_dark?ElementTheme.Dark:ElementTheme.Light};
        root.SizeChanged+=(_,e)=>{
            if(_closed||root!=_surface||e.NewSize.Width<=0)return;
            bool compact=e.NewSize.Width<710;
            if(compact!=_compact){_compact=compact;DispatcherQueue.TryEnqueue(Draw);}
        };
        if(_compact){root.RowDefinitions.Add(new(){Height=GridLength.Auto});root.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});}
        else{root.ColumnDefinitions.Add(new(){Width=new(202)});root.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});}
        Place(root,Rail());
        var main=Rows(0,1,0);
        Place(root,main,_compact?0:1,_compact?1:0);
        var head=Stack(8,true);
        head.Children.Add(Text(_page switch{Page.History=>Ui("我的反馈"),Page.Detail=>Ui("反馈详情"),Page.Update=>Ui("软件更新"),Page.Preview=>Ui("确认反馈"),_=>Ui("问题反馈")},22,true));
        var title=Pair(head,HeaderAction());
        title.Margin=new(_pad,_compact?12:24,_pad,15);
        Place(main,title);
        _body=Stack(15);
        _body.VerticalAlignment=VerticalAlignment.Top;
        _body.Margin=new(_pad,3,_pad,18);
        _scroll=Place(main,new ScrollViewer{Content=_body,HorizontalScrollMode=ScrollMode.Disabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalContentAlignment=HorizontalAlignment.Stretch},0,1);
        _hint=Text("",12,false,Amber);_hint.Visibility=Visibility.Collapsed;
        var actions=_page switch{
            Page.Update=>UpdatePanel(),Page.Preview=>Preview(),Page.History=>History(),Page.Detail=>Detail(),_=>Form()};
        var lower=Stack(6);
        lower.Children.Add(_hint);lower.Children.Add(actions);
        Place(main,new Border{BorderBrush=Line,BorderThickness=new(0,1,0,0),
            Padding=new(_pad,13,_pad,16),Child=lower},0,2);
        Content=root;
    }

    private void Hint(string message,bool error=true)
    {
        if(_closed)return;
        _hint.Visibility=string.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
        _hint.Text=message;_hint.Foreground=error?Amber:Blue;
    }
    private static void Launch(string url)
    {
        using var proc=Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    }
}
