using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using WinKey=Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private CreationBoard? _board;
    private bool _openingBoard;
    private static FrameworkElement BoardSwitch(bool active,Action board,Action edit)
    {
        var row=Rail(2);
        row.Children.Add(Word(Ui("创作板"),Ui("创作板   Ctrl+Shift+B"),board,68,height:25,fill:active?Raised:null));
        row.Children.Add(Word(Ui("精剪"),Ui("进入精剪"),edit,61,height:25,fill:active?null:Raised));
        var box=Tile(Well,9);
        box.Padding=new(3);box.Child=row;box.HorizontalAlignment=HorizontalAlignment.Center;
        box.VerticalAlignment=VerticalAlignment.Center;
        return box;
    }

    private async Task StartBoard(string path)
    {
        await ImportMany([path]);
        if(Ready||EmptyProject)await OpenBoard();
    }

    private async Task OpenBoard()
    {
        if(_board!=null||_openingBoard||_closed||_dialog||_loading||_take!=null||_exportCancel!=null||Working)return;
        _openingBoard=true;
        try
        {
            if(_workspaceBridge!=null){Notify(Ui("请先断开外部助手，以免同时修改镜头。"));return;}
            PausePlayback();
            if(_project==null)
            {
                if(Ready)
                {
                    if(_autoSave){if(!await SaveSnapshot(null,true)||_project==null)return;}
                    else if(!await SaveProject())return;
                }
                else if(await CreateBlank()==null)return;
            }
            if(_project==null||_closed)return;
            string project=_project,key=AppStorage.StorePath(project);
            var (index,page)=await Task.Run(()=>(BoardStore.Library(),BoardStore.Load(key)));
            if(_closed||_project!=project||_loading||_dialog||Working)return;
            CloseCatalog();HideGuide();HideHover();ParkPreview(true);
            _board=new(this,key,index,page);
            _board.Mount();
        }
        catch(Exception ex)
        {
            _board?.Dispose();_board=null;ParkPreview(false);
            Notify(Ui("无法打开创作板。")+ex.Message);
        }
        finally{_openingBoard=false;}
    }

    private sealed partial class CreationBoard(EditorWindow e,string key,BoardIndex archive,BoardPage document):IDisposable
    {
        internal readonly Grid Root=Matrix(rows:[44,-1,0]);
        private readonly CancellationTokenSource _cancel=new();
        private readonly DispatcherQueue _dispatcher=e.DispatcherQueue;
        private readonly Grid _middle=Matrix([0,-1]);
        private readonly Grid _desk=new();
        private readonly Grid _strip=new();
        private readonly TextBlock _status=Copy("",11,Sub);
        private BoardIndex _index=archive;
        private BoardPage _page=document;
        private long _written=document.Revision;
        private BoardView _view=document.View;
        private DispatcherQueueTimer? _saveDelay;
        private FileSystemWatcher? _watch;
        private readonly SemaphoreSlim _saveGate=new(1);
        private bool _closed,_busy,_leaving,_expanded,_saveConflict;
        private Button _undo=null!,_redo=null!,_export=null!,_exchange=null!;
        private string Group=>_index.Group(key);
        private StoryShot[] _shots=[];
        private int _target=-1;
        private StoryShot? Target=>_target>=0&&_target<_shots.Length?_shots[_target]:null;
        private BoardPart? _audition;
        private readonly List<BoardPage?> _past=[],_future=[];
        internal bool Dirty=>_page.Revision!=_written;
        internal bool Parked=>!_expanded||_audition!=null;
        internal bool Busy=>_busy||_leaving;
        private bool Alive=>!_closed&&!e._closed&&e._board==this;

        public void Mount()
        {
            Root.Background=ColorOf(Chrome);
            Put(e._root,Root);Grid.SetRowSpan(Root,4);Canvas.SetZIndex(Root,14);Canvas.SetZIndex(e._toastBox,20);
            Put(Root,_middle,0,1);
            Put(Root,_strip,0,2);
            Put(_middle,_desk,1);
            Header();
            BuildDrawer();
            BuildCanvas();
            ReadShots();
            FillDrawer();
            Story();
            if(_page.Nodes.Length==0&&_page.Revision==0)Seed();
            Directory.CreateDirectory(BoardStore.Home);
            _watch=new(BoardStore.Home,"index.json"){NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite};
            _watch.Renamed+=NewMedia;_watch.Created+=NewMedia;_watch.Changed+=NewMedia;
            _watch.EnableRaisingEvents=true;
            InterfaceMotion.Page(Root,1);
            RefreshButtons();
        }

        private int _notice;
        private void NewMedia(object sender,FileSystemEventArgs args)
        {
            int ticket=Interlocked.Increment(ref _notice);
            _dispatcher.TryEnqueue(async ()=>
            {
                if(!Alive)return;
                await Task.Delay(150);
                if(!Alive||ticket!=_notice)return;
                try
                {
                    var next=await Task.Run(BoardStore.Library);
                    if(!Alive||ticket!=_notice)return;
                    var fresh=next.Media.LastOrDefault(m=>BoardStore.Same(m.Group,Group)&&m.Kind==BoardKind.Recording&&!_index.Media.Contains(m));
                    _index=next;FillDrawer();
                    if(fresh!=null)e.Notify(Ui("已存入「")+e._name+"」  ·  "+fresh.Title);
                }
                catch(Exception ex){if(Alive)e.Notify(ex.Message);}
            });
        }

        private void Header()
        {
            var bar=Put(Root,Matrix([-1,0,-1]));
            bar.Background=ColorOf(Chrome);bar.BorderBrush=ColorOf(Faint);bar.BorderThickness=new(0,0,0,1);
            bar.Padding=new(11,0,13,0);
            var left=Put(bar,Rail(5));
            left.Children.Add(e.WindowLamps());left.Children.Add(BaiCutBrand.Logo(19));
            left.Children.Add(Copy("BaiCut",13,Text,650));
            left.Children.Add(Line(true));
            Button project=null!;
            project=Choice(e._name,Ui("项目与录制"),()=>e.Menu(project,Projects()),136,29,Chrome);
            left.Children.Add(project);
            var drag=Put(bar,new Grid{Background=ColorOf(Chrome,0)});
            Grid.SetColumnSpan(drag,3);Canvas.SetZIndex(drag,-1);
            drag.PointerPressed+=(_,a)=>
            {
                if(!a.GetCurrentPoint(drag).Properties.IsLeftButtonPressed)return;
                a.Handled=true;ReleaseDrag();SystemMove(e._hwnd,0x0112,0xF012,0);
            };
            Put(bar,BoardSwitch(true,()=>Expand(false),()=>_=Leave()),1);
            var right=Put(bar,Rail(5),2);right.HorizontalAlignment=HorizontalAlignment.Right;
            _status.MaxWidth=88;right.Children.Add(_status);
            right.Children.Add(_undo=Glyph("undo",Ui("撤销   Ctrl+Z"),()=>History(false)));
            right.Children.Add(_redo=Glyph("redo",Ui("重做   Ctrl+Y"),()=>History(true)));
            right.Children.Add(Line(true));
            right.Children.Add(Glyph("sparkle",Ui("素材来源和本机助手"),()=>_=Sources()));
            right.Children.Add(_exchange=Glyph("export",Ui("交接剪辑 · OTIOZ 或剪映"),()=>_=Exchange()));
            right.Children.Add(_export=Word(Ui("导出"),Ui("导出当前版本"),()=>_=Leave(true),60,height:29,fill:Raised));
        }

        private IEnumerable<(string,Action)> Projects()
        {
            yield return (Ui("开始录制到本项目"),e.StartRecorder);
            yield return (Ui("导入素材…"),()=>_=PickFiles());
            if(e.Ready)yield return (Ui("交接剪辑 · OTIOZ 或剪映"),()=>_=Exchange());
            yield return (Ui("AI 设置…"),()=>_=e.AISettings());
            yield return (Ui("保存   Ctrl+S"),()=>_=SaveAll());
            yield return (Ui("复制为新版本…"),()=>_=NewVersion(false));
            yield return (Ui("项目库"),async ()=>{if(await Leave())e.OpenCatalog();});
            yield return (Ui("新建项目…"),async ()=>{if(await Leave()&&await e.CreateBlank()!=null)await e.OpenBoard();});
        }

        private void ReadShots(Guid? preferred=null)
        {
            _shots=e.Ready?StoryShot.Read(e.Edit):[];
            _target=preferred.HasValue?Array.FindIndex(_shots,x=>x.Id==preferred):
                Array.FindIndex(_shots,x=>x.Start<=e._position&&x.End>e._position);
            if(_target<0)_target=_shots.Length-1;
        }

        private void RefreshButtons()
        {
            Enable(_undo,_past.Count!=0||e._session?.CanUndo==true);
            Enable(_redo,_future.Count!=0||e._session?.CanRedo==true);
            Enable(_export,e.Ready);Enable(_exchange,e.Ready);
        }

        // A null entry delegates to the same edit session as the precise timeline.
        private void Remember(BoardPage? previous)
        {
            _past.Add(previous);_future.Clear();
            if(_past.Count>80)_past.RemoveAt(0);
            RefreshButtons();
        }
        private void History(bool redo)
        {
            if(Busy||e._dialog||_audition!=null)return;
            if(_focused!=null)Unfocus();
            var list=redo?_future:_past;
            var inverse=redo?_past:_future;
            BoardPage? old=list.Count>0?list[^1]:null;
            if(old==null)
            {
                if(e._session==null||!(redo?e._session.Redo():e._session.Undo()))return;
                inverse.Add(null);TimelineChanged(e.Edit.At(e._session.Selected),false);
            }
            else
            {
                inverse.Add(_page);Change(old,false);ResetCards();FillDrawer();Story();
                if(_expanded)ShowInspector();
            }
            if(list.Count>0)list.RemoveAt(list.Count-1);
            RefreshButtons();
        }

        private void Change(BoardPage page,bool remember=true)
        {
            if(remember)Remember(_page);
            _page=page with{View=_view,Revision=_page.Revision+1};
            _status.Text=Ui("待保存");
            if(_saveDelay==null)
            {
                _saveDelay=e.DispatcherQueue.CreateTimer();
                _saveDelay.Interval=TimeSpan.FromMilliseconds(420);_saveDelay.IsRepeating=false;
                _saveDelay.Tick+=async (_,_)=>await Flush();
            }
            _saveDelay.Start();
        }

        internal async Task<bool> Flush()
        {
            _saveDelay?.Stop();
            await _saveGate.WaitAsync();
            try
            {
                while(Dirty&&!_closed)
                {
                    var copy=_page;long rev=_written;
                    await Task.Run(()=>BoardStore.Save(key,copy,rev));
                    _written=copy.Revision;
                }
                if(Alive)_status.Text=Ui("已保存");
                return !Dirty;
            }
            catch(Exception ex)
            {
                if(ex is BoardConflict)_saveConflict=true;
                if(Alive){_status.Text=Ui("未保存");e.Notify(ex.Message);}
                return false;
            }
            finally{_saveGate.Release();}
        }

        private async Task<bool> SaveAll()
        {
            if(!await Flush())return false;
            try{return !e.Dirty||await e.SaveSnapshot(null,false);}
            catch(Exception ex){e.Notify(ex.Message);return false;}
        }

        internal async Task<bool> Leave(bool export=false)
        {
            if(Busy||!Alive||e._dialog)return false;
            if(_audition!=null&&!await ResolveAudition(export))return false;
            if(!Alive||Busy)return false;
            _leaving=true;
            if(!await Flush()||!Alive){_leaving=false;return false;}
            Dispose();e._board=null;
            e.ParkPreview(false);
            e.UpdateEditor();
            if(e.Ready)
            {
                e.FollowCursor();
                if(e._loadedEdit!=e.Edit)await e.RebuildPreview();
                else e.Seek(e._position);
                foreach(var a in e._assets.Values)e.StartThumbnails(a);
            }
            if(export&&e.Ready)await e.ExportDialog();
            return true;
        }

        public void Dispose()
        {
            if(_closed)return;
            _closed=true;_watch?.Dispose();_saveDelay?.Stop();_cancel.Cancel();_apiKey="";_lastPeaks=null;
            StopPart();RestoreStage();e._root.Children.Remove(Root);
            _plane.Children.Clear();_desk.Children.Clear();_files.Children.Clear();_strip.Children.Clear();
            Root.Children.Clear();_images.Clear();_cards.Clear();_known.Clear();_past.Clear();_future.Clear();
        }

        internal void Key(KeyRoutedEventArgs a)
        {
            if(Busy||e._dialog||e._root.XamlRoot==null||a.OriginalSource is TextBox or PasswordBox||
                FocusManager.GetFocusedElement(e._root.XamlRoot) is TextBox or PasswordBox)return;
            if(a.KeyStatus.WasKeyDown&&a.Key is WinKey.Space or WinKey.Delete)return;
            if(KeyIsDown(WinKey.Control))
            {
                switch(a.Key)
                {
                    case WinKey.Z:History(KeyIsDown(WinKey.Shift));break;
                    case WinKey.Y:History(true);break;
                    case WinKey.S:_=SaveAll();break;
                    case WinKey.V:_=Paste();break;
                    case WinKey.I:case WinKey.O:_=PickFiles();break;
                    case WinKey.E:_=Leave(true);break;
                    case WinKey.B:_=Leave();break;
                    case WinKey.F:Drawer(true);_query.Focus(FocusState.Keyboard);break;
                    default:return;
                }
            }
            else switch(a.Key)
            {
                case WinKey.Escape:if(_audition!=null)Audition(null);else if(_expanded)Expand(false);else if(_focused!=null)Unfocus();else _=Leave();break;
                case WinKey.Space:Play();break;
                case WinKey.I:case WinKey.O:MarkPoint(a.Key==WinKey.I);break;
                case WinKey.Delete:if(!_expanded)RemoveNode(_selected);break;
                case WinKey.Left:case WinKey.Right:if(_expanded)SelectShot(_target+(a.Key==WinKey.Left?-1:1));break;
                case WinKey.Number0:Fit();break;
                default:return;
            }
            a.Handled=true;
        }
    }
}
