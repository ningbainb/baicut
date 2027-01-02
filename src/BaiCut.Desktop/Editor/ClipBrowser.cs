using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using WinKey=Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private ClipBrowser? _clipBrowser;
    private Inspector? _previousShelf;
    private void ToggleClipIndex()
    {
        if(_shelf==Inspector.ClipList)
        {
            _shelf=_previousShelf;
            _previousShelf=null;
        }
        else
        {
            if(!Ready){Notify(Ui("先添加一段视频。"));return;}
            if(_focusMode)FocusPreview();
            _previousShelf=_shelf;
            _shelf=Inspector.ClipList;
            _clipBrowser=new(this);
        }
        DrawInspector();
    }

    // Only one bounded slice of rows is mounted. All pictures come from the
    // timeline thumbnail pool. Seeking does not reconstruct or filter the list.
    private sealed partial class ClipBrowser
    {
        private const double Height=61;
        private readonly EditorWindow e;
        private readonly Grid _host=Matrix(rows:[0,0,-1]);
        private readonly TextBox _find=InlineText("",Ui("搜索片段、字幕或标记"));
        private readonly TextBlock _summary=Copy("",11.5,Sub);
        private readonly TextBlock _hint=Copy("",11.5,Sub);
        private readonly Canvas _content=new(){VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Stretch};
        private readonly ScrollViewer _view=new(){VerticalContentAlignment=VerticalAlignment.Top,HorizontalScrollMode=ScrollMode.Disabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        private readonly Dictionary<int,Grid> _rows=[];
        private EditSnapshot? _snapshot;
        private ClipIndex? _index;
        private string? _project;
        private Dictionary<string,BoardMedia>? _labels;
        private ClipIndex.Section[] _matches=[];
        private int _generation,_selected=-1,_drag=-1,_interest;
        private bool _queued,_filtered;
        private string? _displayedTerm;
        private bool MatchesQuery=>Current&&_displayedTerm==_find.Text.Trim();
        private long _begin=-1,_end=-1;
        private bool Active=>!e._closed && e._clipBrowser==this && e._shelf==Inspector.ClipList && e.Ready;
        private bool Current=>Active&&_snapshot==e.Edit&&_index!=null;
        public ClipBrowser(EditorWindow editor)
        {
            e=editor;
            _project=e._project;
            _labels=e._archive?.Items;
            _host.Padding=new(10,8,9,0);
            var header=Put(_host,Matrix([30,-1]));
            Put(header,Glyph("left",Ui("返回上一个面板"),e.ToggleClipIndex,14,28));
            Put(header,_find,1);
            var toolbar=Put(_host,Matrix([-1,0]),0,1);toolbar.Height=32;toolbar.Padding=new(4,0,4,0);
            Put(toolbar,_summary);
            Put(toolbar,_hint,1);
            Put(_host,_view,0,2);_view.Content=_content;
            _view.SizeChanged+=(_,_)=>Schedule();
            _view.ViewChanged+=(_,_)=>Schedule();
            _find.Loaded+=(_,_)=>{if(Active)_find.Focus(FocusState.Programmatic);};
            _find.TextChanged+=(_,_)=>Filter(true);
            _host.PreviewKeyDown+=(_,args)=>HandleKey(args);
            _host.Loaded+=(_,_)=>Schedule();
            e._binBody.Children.Clear();
            e._binBody.Children.Add(_host);
        }

        public bool ClearSearch()
        {
            if(_find.Text.Length==0)return false;
            _find.Text="";return true;
        }

        public async void Sync()
        {
            if(!Active)return;
            if(_snapshot==e.Edit){Highlight();return;}
            var state=_snapshot=e.Edit;
            int ticket=++_generation;
            _index=null;_displayedTerm=null;
            _summary.Text=Ui("正在整理片段…");
            _matches=[];_rows.Clear();_content.Children.Clear();_drag=-1;
            var names=e._assets.ToDictionary(p=>p.Key,p=>AppStorage.StorePath(p.Value.Path));
            var project=e._project;
            var key=project==null?null:AppStorage.StorePath(project);
            var labels=project==_project?_labels:null;
            try
            {
                var index=await Task.Run(()=>{
                    var notes=BoardPage.Empty.Notes;
                    if(key!=null)
                    {
                        // Reuse shelf labels. Direct entry only needs to look up this project's sources once.
                        if(labels==null)
                        {
                            labels=new(StringComparer.OrdinalIgnoreCase);
                            try
                            {
                                var files=names.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
                                var db=BoardStore.Library();
                                var group=db.Group(key);
                                foreach(var m in db.Media)
                                    if(files.Contains(m.Key)&&BoardStore.Same(m.Group,group))labels[m.Key]=m;
                            }
                            catch(Exception){/* A source filename remains searchable without the optional shelf. */}
                        }
                        try{notes=BoardStore.Load(key).Notes;}
                        catch(Exception){/* A damaged optional board must not block timeline navigation. */}
                    }
                    return ClipIndex.Build(state,id=>Path.GetFileNameWithoutExtension(names[id]),
                        id=>notes.TryGetValue(id,out var meta)?(meta.Name,meta.Note):("",""),
                        id=>labels?.GetValueOrDefault(names[id])?.Title??"");
                });
                if(!Active||ticket!=_generation||e.Edit!=state)return;
                _project=project;_labels=labels;
                _index=index;
                Filter(false);
            }
            catch(Exception){if(Active&&ticket==_generation)_summary.Text=Ui("无法读取片段列表。");}
        }

        private async void Filter(bool wait,bool openFirst=false)
        {
            if(!Current)return;
            int ticket=++_generation;
            string term=_find.Text.Trim();
            bool filtered=term.Length>0;
            try
            {
                if(wait&&filtered)await Task.Delay(120);
                if(ticket!=_generation||!Current)return;
                var index=_index!;
                var results=filtered?await Task.Run(()=>index.Search(term).Take(20001).ToArray()):index.Sections;
                if(ticket!=_generation||!Current||term!=_find.Text.Trim())return;
                _matches=results;_displayedTerm=term;_filtered=filtered;
                if(!openFirst&&_filtered&&results.Length==1)Prime(results[0].Position);
                _selected=-1;_begin=_end=-1;
                _rows.Clear();_content.Children.Clear();
                _summary.Text=_filtered?(results.Length==0?Ui("没有匹配的片段"):UiF($"{results.Length} 条结果")):
                    UiF($"{results.Length} 段 · {Stamp(e.Edit.Duration)}");
                _hint.Text=_filtered?Ui("清除搜索后排序"):Ui("拖动可排序");
                _content.Height=results.Length*Height;
                _content.UpdateLayout();
                int start=_filtered?0:index.SectionAt(e._position);
                _view.ChangeView(null,Math.Max(0,(start-2)*Height),null,true);
                Highlight();
                Schedule();
                if(openFirst&&results.Length>0)Go(0);
            }
            catch(Exception){if(Current&&ticket==_generation)_summary.Text=Ui("无法读取片段列表。");}
        }

        private void Schedule()
        {
            if(_queued)return;
            _queued=e.DispatcherQueue.TryEnqueue(()=>{
                _queued=false;
                if(!Current||_view.ActualWidth<60)return;
                int first=Math.Max(0,(int)(_view.VerticalOffset/Height)-2);
                int end=Math.Min(_matches.Length,first+(int)Math.Ceiling(_view.ActualHeight/Height)+5);
                foreach(var n in _rows.Keys.Where(n=>(n<first||n>=end)&&n!=_drag).ToArray())
                { _content.Children.Remove(_rows[n]);_rows.Remove(n); }
                for(int i=first;i<end;i++)
                {
                    if(!_rows.TryGetValue(i,out var row))
                    {
                        _rows[i]=row=Item(i);
                        Pin(_content,row,0,i*Height);
                    }
                    row.Width=Math.Max(1,_view.ActualWidth-7);
                }
            });
        }
        public void Highlight()
        {
            if(!Current||e._position>=_begin&&e._position<_end)return;
            int section=_index!.SectionAt(e._position);
            var shot=_index.Sections[section].Shot;
            _begin=shot.Start;_end=shot.End;
            int n=section;
            if(_filtered)
            {
                int lo=0,hi=_matches.Length;
                while(lo<hi)
                {
                    int mid=(lo+hi)/2;
                    if(_matches[mid].Shot.First<shot.First)lo=mid+1;else hi=mid;
                }
                n=lo<_matches.Length&&_matches[lo].Shot==shot?lo:-1;
            }
            Select(n);
            if(n>=0&&e.Playing&&!_filtered&&_drag<0&&_view.ActualHeight>0)
                Reveal(n);
        }

        private void Select(int n)
        {
            if(_selected==n)return;
            if(_rows.TryGetValue(_selected,out var old))old.Background=null;
            _selected=n;
            if(_rows.TryGetValue(n,out var row))row.Background=ColorOf(Tint);
        }

        private void Reveal(int n)
        {
            if(n*Height<_view.VerticalOffset||(n+1)*Height>_view.VerticalOffset+_view.ActualHeight)
                _view.ChangeView(null,Math.Max(0,(n-1)*Height),null,true);
        }

        private void Prime(long at)
        {
            if(!Current||e._quality!=2160||e._position==at||e._opening||e.Playing||e._take!=null||
               e._scrubPointer!=null||e._clock.IsRunning||e._catalogWindow!=null||e._board!=null||
               e._player?.Direct is not {Edited:true} gpu||gpu.CanSeekDirect(at))return;
            e._seekPresenter?.Expect(at,prefetch:true);
        }

        private void Go(int n)
        {
            if(!MatchesQuery||(uint)n>=(uint)_matches.Length)return;
            var match=_matches[n];
            e.PausePlayback();e.ClearGroup();e._rangeAnchor=null;e._chosenLayer=null;e._cueId=null;
            e._session!.Select(e.Edit.Find(match.Position));
            e.Seek(match.Position);e.FollowCursor(true);
            e._tab=Inspector.Canvas;e.HighlightSelection();e.DrawInspector();
            Select(n);Reveal(n);
        }

        private bool Movable()=>MatchesQuery&&!_filtered&&!e.Working&&!e._dialog&&e.CanWrite(true,false);

        private void Move(int from,int to)
        {
            if(!Movable()||from==to||(uint)from>=(uint)_matches.Length||(uint)to>=(uint)_matches.Length)return;
            e.PausePlayback();
            if(!e._session!.MoveShot(_matches[from].Shot,to))
            { e.Notify(Ui("当前片段无法移动。"));return; }
            e._chosenLayer=null;e._cueId=null;e._rangeAnchor=null;
            e.ClearGroup();
            e.Changed(e.Edit.At(e._session.Selected));
            e.FollowCursor(true);
        }

        private void HandleKey(KeyRoutedEventArgs args)
        {
            if(args.Key==WinKey.Escape)
            {
                args.Handled=true;
                if(_find.Text.Length>0)_find.Text="";else e.ToggleClipIndex();
                return;
            }
            if(!Current)return;
            if(args.Key==WinKey.Enter&&_find.FocusState!=FocusState.Unfocused)
            {
                args.Handled=true;
                if(!args.KeyStatus.WasKeyDown)
                {
                    if(MatchesQuery)Go(0);
                    else Filter(false,true);
                }
                return;
            }
            if(_matches.Length==0||args.Key is not (WinKey.Up or WinKey.Down))return;
            args.Handled=true;
            int delta=args.Key==WinKey.Up?-1:1;
            if(KeyIsDown(WinKey.Control))
            {
                if(!args.KeyStatus.WasKeyDown)
                {
                    if(_filtered)e.Notify(Ui("清除搜索后排序"));
                    else Move(_selected,_selected+delta);
                }
            }
            else Go(Math.Clamp(_selected+delta,0,_matches.Length-1));
        }

        private Grid Item(int i)
        {
            var entry=_matches[i];
            var shot=entry.Shot;
            var clip=_snapshot!.Clips[shot.First];
            var row=Matrix([-1,26]);
            row.CornerRadius=new(9);row.Height=Height-4;
            if(_selected==i)row.Background=ColorOf(Tint);
            var body=Matrix([14,53,7,-1]);
            body.Margin=new(4,0,0,0);
            Put(body,Mark(_filtered?"right":"\uE700",11,Sub));
            var cover=Put(body,Tile(Well,5),1);cover.Height=33;
            if(!clip.HasMask&&e._thumbs.TryGetValue(clip.SourceId,out var frames)&&frames.Length>0&&e._assets.TryGetValue(clip.SourceId,out var asset))
            {
                int at=(int)Math.Clamp((clip.Start+clip.Length/2)*frames.Length/(double)Math.Max(1,asset.Duration),0,frames.Length-1);
                cover.Child=new Image{Source=frames[at],Stretch=Stretch.UniformToFill};
            }
            else cover.Child=Copy((i+1).ToString("00"),11,Sub,600);
            var label=Put(body,Matrix(rows:[-1,-1]),3);
            var name=Put(label,Copy(entry.Title,12,Text,610));name.VerticalAlignment=VerticalAlignment.Bottom;
            string when=Stamp(entry.Position,true);
            var sub=Put(label,Copy(shot.Count>1?when+UiF($" · {shot.Count} 个切片"):when,10.5,Sub),0,1);
            sub.VerticalAlignment=VerticalAlignment.Top;sub.Margin=new(0,3,0,0);
            var hint=entry.Title+"  "+sub.Text+(_filtered?"":Ui(" · 拖动或 Ctrl+↑/↓ 换序"));
            var button=Put(row,ActionKey(body,hint,()=>Go(i),0,Height-4));
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.VerticalContentAlignment=VerticalAlignment.Stretch;
            if(e._quality==2160)
            {
                button.PointerEntered+=async (_,_)=>{
                    int ticket=++_interest;
                    await Task.Delay(140);
                    if(ticket==_interest&&_drag<0&&button.IsLoaded)Prime(entry.Position);
                };
                button.PointerExited+=(_,_)=>_interest++;
            }
            button.CanDrag=button.AllowDrop=!_filtered;
            button.DragStarting+=(_,a)=>{
                if(!Movable()){a.Cancel=true;return;}
                _drag=i;a.Data.SetText("BaiCut/clip");a.AllowedOperations=DataPackageOperation.Move;
            };
            button.DropCompleted+=(_,_)=>{_drag=-1;Schedule();};
            button.DragOver+=(_,a)=>{
                if(_drag<0||_drag==i||!Current)return;
                a.Handled=true;a.AcceptedOperation=DataPackageOperation.Move;
                a.DragUIOverride.Caption=_drag<i?Ui("移到此段后"):Ui("移到此段前");
                row.BorderBrush=ColorOf(AccentBlue);
                row.BorderThickness=_drag<i?new(0,0,0,2):new(0,2,0,0);
            };
            button.DragLeave+=(_,_)=>row.BorderThickness=new(0);
            button.Drop+=(_,a)=>{
                row.BorderThickness=new(0);
                if(_drag<0)return;
                var from=_drag;_drag=-1;a.Handled=true;Move(from,i);
            };
            Button menu=null!;
            IEnumerable<(string,Action)> Actions()
            {
                if(_filtered)yield return (Ui("在原顺序中显示"),()=>{Go(i);_find.Text="";});
                else
                {
                    if(i>0)yield return (Ui("前移    Ctrl+↑"),()=>Move(i,i-1));
                    if(i<_matches.Length-1)yield return (Ui("后移    Ctrl+↓"),()=>Move(i,i+1));
                }
                yield return (Ui("定位播放头"),()=>Go(i));
            }
            menu=Put(row,Glyph("\uE712",Ui("片段操作"),()=>e.Menu(menu,Actions()),14,25,Sub),1);
            button.RightTapped+=(_,a)=>{a.Handled=true;e.Menu(menu,Actions());};
            return row;
        }
    }
}
