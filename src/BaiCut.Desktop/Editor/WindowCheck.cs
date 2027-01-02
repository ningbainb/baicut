#if BAICUT_DIAGNOSTICS
using System.Runtime.InteropServices;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinKey=Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    [DllImport("user32.dll",EntryPoint="SendMessageW")] private static extern nint TestMessage(nint hwnd,uint message,nint key,nint data);
    [DllImport("user32.dll",EntryPoint="PostMessageW")] private static extern bool PostTestKey(nint hwnd,uint message,nint key,nint data);
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll")] private static extern bool IsChild(nint parent,nint child);

    private async Task CheckWindow(string folder,Func<Func<bool>,string,Task> wait)
    {
        AppStorage.DiagnosticHome=Directory.CreateDirectory(Path.Combine(folder,"fixture-data")).FullName;
        _autoSave=_prepareIdle=false;
        await ImportMany([Path.Combine(folder,"sample.mp4")]);
        await wait(()=>Ready&&!_opening&&!_loading&&_player!=null&&_thumbs.Count>0,"open synthetic project");
        SwitchTab(Inspector.Library);
        _root.UpdateLayout();
        int Hit(FrameworkElement target,double fraction=.5)
        {
            var at=target.TransformToVisual(_root).TransformPoint(new(target.ActualWidth*fraction,target.ActualHeight*.5));
            double scale=_root.XamlRoot.RasterizationScale;
            var p=new PointInt32((int)(at.X*scale),(int)(at.Y*scale));
            if(!Native.ClientToScreen(_hwnd,ref p))throw new InvalidDataException("Missing test window");
            return (int)TestMessage(_hwnd,0x0084,0,(p.X&0xffff)|(p.Y<<16));
        }
        await Task.Delay(140);
        int caption=Hit((FrameworkElement)_status.Parent);
        int command=Hit(_exportKey);
        Program.Trace($"Header hit {caption}, export hit {command}");
        int spaces=0;
        _root.AddHandler(UIElement.KeyDownEvent,new Microsoft.UI.Xaml.Input.KeyEventHandler((_,a)=>
        {
            if(a.Key==WinKey.Space)spaces++;
        }),true);
        async Task Space(bool play)
        {
            // Use messages to this off-screen process only. Never inject desktop input.
            nint receiver=GetFocus();
            if(receiver!=_hwnd&&!IsChild(_hwnd,receiver))receiver=_hwnd;
            int count=spaces;
            if(!PostTestKey(receiver,0x100,32,0x390001)||!PostTestKey(receiver,0x101,32,unchecked((int)0xC0390001)))
                throw new InvalidDataException("Local input dispatch failed");
            await wait(()=>spaces>count,"space routed");
            await Task.Delay(90);
            if(spaces!=count+1||_clock.IsRunning!=play||_shelf!=Inspector.Library)
                throw new InvalidDataException($"Space activated focused tool or changed playback twice, events={spaces}, running={_clock.IsRunning}, shelf={_shelf}");
        }
        Seek(135000);
        await wait(()=>!_seeking&&!_opening,"seek before keyboard play");
        foreach(var button in new[]{_nav[Inspector.Library],_presetButton})
        {
            if(!button.Focus(FocusState.Programmatic))throw new InvalidDataException("Cannot focus real editor button");
            await Space(true);await Space(false);
            if(_position<120000)throw new InvalidDataException("Space restarted instead of resuming");
        }
        Program.Trace($"Focused command space OK · {spaces} events · {_position}");
        if(caption!=2||command!=1)throw new InvalidDataException("Header caption must be draggable and export must stay interactive.");
        await Persist(Path.Combine(folder,"test.baicut.json"));
        OpenCatalog(new());
        await wait(()=>_catalogSearch?.ActualWidth>0&&_captions.Count==2,"catalog layout");
        await Task.Delay(120);
        if(Hit(_captions[^1].Area)!=2||Hit(_catalogSearch!)!=1)throw new InvalidDataException("Project library caption or search box.");
        CloseCatalog();
        await wait(()=>_captions.Count==1,"dismiss catalog");
        await OpenBoard();
        await wait(()=>_board!=null&&_captions.Count==2&&_captions[^1].Area.ActualWidth>0,"board layout");
        await Task.Delay(200);
        var board=_captions[^1];
        if(board.Exclude.Length!=3||board.Exclude.Any(c=>Hit(c)!=1)||
            !Enumerable.Range(1,19).Any(i=>Hit(board.Area,i/20d)==2))
            throw new InvalidDataException("Board controls or drag regions overlap.");
        if(!await _board!.Leave())throw new InvalidDataException("Board stayed open.");
        await wait(()=>_captions.Count==1&&Hit((FrameworkElement)_status.Parent)==2,"restore main caption");
        Program.Trace("Window controls OK · caption, search, board, keyboard and playback");
    }
}
#endif
