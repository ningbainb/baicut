using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace BaiCut.Desktop;

// DogSC 648c2d7: SpringMotion, AppPageMotion and EditorPopover. Only animate
// presentation properties. Never keep a page, a device or a player in the cache.
internal static class InterfaceMotion
{
    private static readonly UISettings Settings = new();
    internal static bool Allowed { get; private set; }

    internal static void Initialize()
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        SyncSettings();
        Settings.AnimationsEnabledChanged += (_, _) => queue.TryEnqueue(SyncSettings);
    }

    private static void SyncSettings()
    {
        Allowed = Settings.AnimationsEnabled &&
            (Program.Inspect==null || Program.FixturePid!=0 || Program.SurfaceCheck || Program.MotionCheck);
#if BAICUT_DIAGNOSTICS
        if(SuppressForCheck)Allowed=false;
#endif
        // WinUI can fail fast when the first brush change tries to start
        // a zero-duration composition transition. One millisecond is below
        // a display interval. Explicit movement is suppressed altogether.
        var resources = Application.Current.Resources;
        ((ScalarTransition)resources["ContactTransition"]).Duration = TimeSpan.FromMilliseconds(Allowed ? 130 : 1);
        ((BrushTransition)resources["FillTransition"]).Duration = TimeSpan.FromMilliseconds(Allowed ? 146 : 1);
    }

#if BAICUT_DIAGNOSTICS
    private static bool SuppressForCheck;
    internal static void ReduceForCheck(){SuppressForCheck=true;SyncSettings();}
    internal static int MenuEntrances {get;private set;}
#endif

    // StartAnimation takes a copy. A short-lived input gesture can retarget
    // these templates without allocating another easing curve for every frame.
    [ThreadStatic] private static Tracks? _tracks;
    // Getting an element's visual takes over its XAML transform channels.
    // Use the thread compositor directly so Translation, CenterPoint and
    // Scale remain under UIElement control.
    private static Tracks Current => _tracks??=new(CompositionTarget.GetCompositorForCurrentThread());

    private sealed class Tracks(Compositor c)
    {
        internal readonly CubicBezierEasingFunction Fade=c.CreateCubicBezierEasingFunction(new(.22f,.75f),new(.24f,1));
        internal readonly CubicBezierEasingFunction Page=c.CreateCubicBezierEasingFunction(new(.25f,.18f),new(.2f,1));
        internal readonly CubicBezierEasingFunction Reveal=c.CreateCubicBezierEasingFunction(new(.2f,.8f),new(.2f,1));
        internal readonly ScalarKeyFrameAnimation Opacity=c.CreateScalarKeyFrameAnimation();
        internal readonly Vector3KeyFrameAnimation Offset=c.CreateVector3KeyFrameAnimation();
        internal readonly Vector3KeyFrameAnimation Scale=c.CreateVector3KeyFrameAnimation();
        internal readonly SpringVector3NaturalMotionAnimation Spring=c.CreateSpringVector3Animation();
        internal readonly Vector3Transition Attack=new(){Duration=TimeSpan.FromMilliseconds(65)};
        internal readonly Vector3Transition Release=new(){Duration=TimeSpan.FromMilliseconds(122)};
        internal readonly Vector3Transition Panel=new(){Duration=TimeSpan.FromMilliseconds(315)};
        internal readonly Vector3Transition Selection=new(){Duration=TimeSpan.FromMilliseconds(245)};
    }

    private static void FadeTo(UIElement target,Tracks tracks,float from,float to,int ms)
    {
        var fade=tracks.Opacity;
        fade.Target="Opacity";
        fade.Duration=TimeSpan.FromMilliseconds(ms);
        fade.InsertKeyFrame(0,from);
        fade.InsertKeyFrame(1,to,tracks.Fade);
        target.StartAnimation(fade);
    }

    private static void MoveIn(UIElement target,Tracks tracks,Vector3 delta,int ms,CompositionEasingFunction curve)
    {
        var motion=tracks.Offset;
        motion.Target="Translation";
        motion.Duration=TimeSpan.FromMilliseconds(ms);
        var rest=target.Translation;
        motion.InsertKeyFrame(0,rest+delta);
        motion.InsertKeyFrame(1,rest,curve);
        target.StartAnimation(motion);
    }

    // A fresh thumb starts at the prior segment. A persistent indicator
    // instead inherits its current presentation position on rapid reversals.
    internal static void Slide(UIElement thumb,double distance)
    {
        if (!Allowed || distance==0) return;
        var spring=Current.Spring;
        spring.Target="Translation";
        spring.Period=TimeSpan.FromMilliseconds(245);
        spring.DampingRatio=.815f;
        spring.InitialValue=new Vector3((float)distance,0,0);
        spring.FinalValue=Vector3.Zero;
        thumb.StartAnimation(spring);
    }

    internal static void Follow(UIElement indicator,double distance,bool animate,bool horizontal=false)
    {
        // Commit the destination to XAML on this input turn. An explicit
        // spring alone leaves its logical value at the previous origin while
        // a window is occluded. An implicit transition follows the displayed
        // position and can be interrupted even between two layout passes.
        indicator.TranslationTransition=!animate || !Allowed ? null :
            horizontal ? Current.Selection : Current.Panel;
        indicator.Translation=horizontal ? new((float)distance,0,0) : new(0,(float)distance,0);
    }

    // Fixed layout. The compositor interpolates between actual input samples,
    // even if the UI clock only wakes up ten times per second.
    internal static void Meter(Border bar,float y)
    {
        var scale=bar.Scale.Y;
        if(Math.Abs(scale-y)<.0001f)return;
        bar.ScaleTransition=Allowed?y>scale?Current.Attack:Current.Release:null;
        bar.Scale=new(1,y,1);
    }

    internal static void Grip(FrameworkElement mark,bool over)
    {
        // RecorderDragGrip extends only the two strokes by three points.
        // Keep the surrounding panel's measure and pointer capture untouched.
        var height=(float)mark.Height;
        mark.CenterPoint=new((float)mark.Width*.5f,height*.5f,0);
        var to=new Vector3(1,over?(height+3)/height:1,1);
        if(!Allowed){mark.Scale=to;return;}
        var spring=Current.Spring;
        spring.Target="Scale";
        spring.InitialValue=null;
        spring.FinalValue=to;
        spring.Period=TimeSpan.FromMilliseconds(245);
        spring.DampingRatio=.815f;
        mark.StartAnimation(spring);
    }

    internal static void Cue(UIElement target,int milliseconds=146,double travel=0)
    {
        if(!Allowed)return;
        var tracks=Current;
        FadeTo(target,tracks,.12f,(float)target.Opacity,milliseconds);
        if(travel!=0)MoveIn(target,tracks,new(0,(float)travel,0),milliseconds,tracks.Reveal);
    }

    internal static void Page(UIElement target,int direction=0)
    {
        if(!Allowed)return;
        var tracks=Current;
        FadeTo(target,tracks,.55f,1,140);
        if(direction!=0)MoveIn(target,tracks,new(Math.Sign(direction)*12,0,0),175,tracks.Page);
    }

    // The measured popup surface moves as a unit. Labels, pointer hit boxes
    // and the HWND never grow on hover. Keep any existing elevation (Z).
    internal static void Popover(FrameworkElement target,bool below)
    {
        if(!Allowed)return;
        var tracks=Current;
        double width=target.ActualWidth>0?target.ActualWidth:target.Width;
        double height=target.ActualHeight>0?target.ActualHeight:target.Height;
        if(!double.IsFinite(width))width=target.DesiredSize.Width;
        if(!double.IsFinite(height))height=target.DesiredSize.Height;
        if(double.IsFinite(width)&&double.IsFinite(height)&&width>0&&height>0)
        {
            target.CenterPoint=new((float)width*.5f,(float)height*.5f,0);
            var scale=tracks.Scale;
            scale.Target="Scale";
            scale.Duration=TimeSpan.FromMilliseconds(190);
            scale.InsertKeyFrame(0,new Vector3(.975f,.975f,1));
            scale.InsertKeyFrame(1,Vector3.One,tracks.Reveal);
            target.StartAnimation(scale);
        }
        MoveIn(target,tracks,new(0,below?-5:5,0),190,tracks.Reveal);
        FadeTo(target,tracks,0,1,120);
    }

    // Preserve native focus, navigation, placement and instant dismissal.
    // Only replace the default entrance, so the two motions cannot stack.
    internal static MenuFlyout Menu()
    {
        var menu=new MenuFlyout { AreOpenCloseAnimationsEnabled=false };
        menu.Opened+=static (sender,_)=>
        {
            if(!Allowed || sender is not MenuFlyout { Items.Count:>0 } flyout)return;
            for(DependencyObject? node=flyout.Items[0];node!=null;node=VisualTreeHelper.GetParent(node))
            {
                if(node is not MenuFlyoutPresenter presenter)continue;
                if(!flyout.IsOpen || !presenter.IsLoaded)break;
                try
                {
                    var owner=flyout.Target;
                    bool below=owner is not {IsLoaded:true} || presenter.TransformToVisual(null).TransformPoint(default).Y >=
                        owner.TransformToVisual(null).TransformPoint(default).Y;
                    Popover(presenter,below);
                }
                catch(UnauthorizedAccessException)
                {
                    // A system presenter can already own these transform
                    // channels. Leave its native layout and focus intact.
                    break;
                }
#if BAICUT_DIAGNOSTICS
                MenuEntrances++;
#endif
                break;
            }
        };
        return menu;
    }

    internal const int LeaveMilliseconds=75;
    internal static void Leave(UIElement target)
    {
        if(Allowed)FadeTo(target,Current,1,0,LeaveMilliseconds);
    }
}
