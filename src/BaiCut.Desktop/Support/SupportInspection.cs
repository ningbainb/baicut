#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class UpdateWindow
{
    internal static async Task InspectAsync(Window owner,string folder)
    {
        var view=new UpdateWindow(owner,false,()=>"blocked"){_checked=true};
        try
        {
            view.UseContext(new("export",new(){["width"]="3840",["height"]="2160",["codec"]="HEVC",["overlays"]="2",
                ["durationMs"]="32000",["elapsedMs"]="54000",["mode"]="software"},"AMD Radeon Graphics"));
            view._draft.Kind=1;
            view._draft.Body="4K 视频叠了两路画中画和双语字幕，导出明显变慢。去掉画中画后，速度就恢复了。";
            view.Navigate(Page.Feedback);view.Activate();
            async Task Capture(string name)
            {
                await Task.Delay(240);
                if(view._surface.ActualWidth<280)throw new InvalidOperationException("Missing support layout.");
                await Inspection.SaveAsync(view._surface,folder,name,(int)view._surface.ActualWidth);
            }
            await Capture("feedback");
            view._draft.Metrics=true;
            view.OpenPreview();
            if(view._frozen==null||view._frozen.Device!=null||view._frozen.Text(true).Contains("3840"))throw new InvalidOperationException("Privacy");
            await Capture("support-preview");
            view._publicCopy=true;view.Draw();await Capture("support-public");
            var ticket=LocalTicket.New(view._frozen) with{State="fixed",Reply="已优化画中画合成，欢迎复查。",Version="0.1.0-alpha.29"};
            await LocalFeedback.Save(ticket);
            var bytes=File.ReadAllBytes(Path.Combine(folder,"Feedback",ticket.Id+".ticket"));
            if(bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(ticket.Key))>=0)throw new InvalidOperationException("Plain receipt");
            await view.LoadTickets();
            if(view._tickets.Single().Report.Json()!=ticket.Report.Json())throw new InvalidOperationException("Local user encryption round trip");
            view.Navigate(Page.History);await Capture("support-history");
            view._selected=ticket;view.Navigate(Page.Detail);await Capture("support-detail");
            view._dark=true;view.Navigate(Page.Feedback);await Capture("support-dark");
            view._dark=false;
            var updateHome=Directory.CreateDirectory(Path.Combine(folder,"Updates"));
            File.WriteAllText(Path.Combine(updateHome.FullName,"daily"),"1");
            view.Status("已是最新版本","当前通道暂无更高版本。");
            view.Navigate(Page.Update);await Capture("updates");
            if(AppUpdates.StartSetup("invalid",()=>null)==null)throw new InvalidOperationException("Installation enabled during checks");
            if(!AppUpdates.SetAutomatic(false)||AppUpdates.Automatic||!AppUpdates.SetAutomatic(true)||!AppUpdates.Automatic)
                throw new InvalidOperationException("Update preferences");
            if(!AppUpdates.SetAutoStage(true)||!AppUpdates.SetAutoInstall(true)||!AppUpdates.AutoInstall||
                !AppUpdates.SetAutoStage(false)||!AppUpdates.SetAutoStage(true)||AppUpdates.AutoInstall)
                throw new InvalidOperationException("Automatic installation consent was not reset");
            view.Status("已验证更新清单","后台下载和退出安装可分别设置。");
            view.Draw();await Capture("support-controls");
            var dpi=Native.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(view))/96d;
            view.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(445*dpi),(int)(670*dpi)));
            view.Navigate(Page.Feedback);await Task.Delay(120);await Capture("support-narrow");
            LocalFeedback.Forget(ticket);
            if((await LocalFeedback.Read()).Count!=0)throw new InvalidOperationException("Local delete failed");
            Program.Trace("Support privacy and receipt passed");
        }
        finally{view.Close();}
    }
}
#endif
