using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using System.Globalization;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static string[] NodeKinds => UiOptions<string[]>(static () => [Ui("文字"),Ui("图片"),Ui("矩形"),Ui("椭圆"),Ui("线条"),Ui("星星"),Ui("箭头"),Ui("爱心"),Ui("矢量贴图")]);
    private static string[] TitleEntries => UiOptions<string[]>(static () => [Ui("无"),Ui("淡入"),Ui("弹出"),Ui("上浮"),Ui("滑入"),Ui("展开"),Ui("逐字"),Ui("扫光"),Ui("旋入")]);
    private static string[] TitleLoops => UiOptions<string[]>(static () => [Ui("无"),Ui("呼吸"),Ui("浮动"),Ui("轻晃"),Ui("闪烁"),Ui("旋转"),Ui("横移")]);
    private static string[] TitleSounds => UiOptions<string[]>(static () => [Ui("关闭"),Ui("轻风"),Ui("落位"),Ui("打字"),Ui("敲击"),Ui("印章"),Ui("倒计时"),Ui("胶片"),Ui("弹跳"),Ui("快门")]);

    private void ArtLevel(StackPanel host,string label,int lo,int hi,int value,Action<int> apply,string unit="%",bool settle=true)
    {
        var row=Matrix([55,-1,52]);Put(row,Copy(label,11.3,Sub,550));
        var slider=Slim(lo,hi,Math.Clamp(value,lo,hi));
        Put(row,TrackControl(slider),1).Margin=new Thickness(0,0,6,0);
        var readout=Put(row,Copy(value+unit,11.1,Text,550),2);readout.HorizontalAlignment=HorizontalAlignment.Right;
        var timer=DispatcherQueue.CreateTimer();timer.IsRepeating=false;timer.Interval=TimeSpan.FromMilliseconds(145);
        timer.Tick+=(_,_)=>{if(slider.IsLoaded)apply((int)slider.Value);};
        slider.ValueChanged+=(_,_)=>{int v=(int)slider.Value;readout.Text=v+unit;
            if(settle){timer.Stop();timer.Start();}else apply(v);};
        host.Children.Add(row);
    }

    private void ArtInspector(StackPanel panel,LayerClip item)
    {
        var card=item.Card!;var art=card.Art!;
        void Save(TitleArt a)=>Modify(item with{Card=a.Card(card.Detail)});
        var builtin=TitleCatalog.Find(art.Preset);
        panel.Children.Add(SectionLabel(builtin!=null&&builtin.Name==card.Detail?Ui(card.Detail):card.Detail));
        Pair(panel,Ui("编辑图层"),Ui("存为模板"),()=>_=Workshop(card,item),()=>_=SaveSelection([item]));
        var nodes=art.Layers.Select((node,index)=>(node,index)).Where(p=>p.node.Kind==TitleShape.Text)
            .GroupBy(x=>x.node.Text).Take(10).ToArray();
        foreach(var group in nodes)
        {
            string prior=group.Key;
            var field=InlineText(prior,Ui("标题文字"));field.MaxLength=160;
            void Commit()
            {
                if(CurrentCard!=item||field.Text==prior)return;
                string value=field.Text.Trim();
                var copy=art.Layers.ToArray();
                foreach(var (_,i) in group)copy[i]=copy[i] with{Text=value};
                Save(art with{Layers=copy});
            }
            field.LostFocus+=(_,_)=>Commit();
            field.KeyDown+=(_,e)=>{if(e.Key==Windows.System.VirtualKey.Enter){e.Handled=true;Commit();}};
            panel.Children.Add(field);
        }
        if(art.Sticker&&art.Layers.Count>=1)
        {
            var n=art.Layers[0];
            void Update(TitleNode node)=>Save(art.Replace(0,node));
            Button color=null!;
            color=Word(Ui("颜色    #")+n.Color.ToString("X6"),Ui("贴图颜色"),()=>ColorMenu(color,c=>Update(n with{Color=c})),0,height:26,fill:Well);
            panel.Children.Add(color);
            if(n.Kind is TitleShape.Icon or TitleShape.Arrow)
            {
                var pen=SelectBox(Ui("画笔"),[Ui("极简"),Ui("手绘"),Ui("立体")],(int)n.Pen);
                pen.SelectionChanged+=(_,_)=>{if(pen.SelectedIndex>=0)Update(n with{Pen=(InkStyle)pen.SelectedIndex});};
                panel.Children.Add(pen);
            }
            ArtLevel(panel,Ui("线宽"),1,240,(int)(n.Stroke*1000),v=>Update(n with{Stroke=v*.001}),"‰");
            if(n.Kind==TitleShape.Arrow)
            {
                panel.Children.Add(Tip(Ui("在画面中拖动箭头两端定位，拖动蓝点改变弧度。")));
                ArtLevel(panel,Ui("弧度"),-100,100,(int)Math.Round(n.Bend*100),v=>Update(n with{Bend=v*.01}));
            }
            if(n.Symbol is "box" or "dashedBox" or "handles" or "dottedFrame" or "square"||n.Kind==TitleShape.Box)
                ArtLevel(panel,Ui("圆角"),0,50,(int)(n.Radius*100),v=>Update(n with{Radius=v*.01}));
            ArtLevel(panel,Ui("宽高比"),20,500,(int)(art.Aspect*100),v=>Save(art with{Aspect=v/100d}));
            ArtLevel(panel,Ui("方向"),-180,180,(int)n.Angle,v=>Update(n with{Angle=v}),"°");
            ArtLevel(panel,Ui("延迟"),0,Math.Min(10000,(int)(item.Length/90)),(int)(n.Delay*1000),v=>Update(n with{Delay=v*.001}),"ms");
            ArtLevel(panel,Ui("入场"),0,2500,(int)(n.Enter*1000),v=>Update(n with{Enter=v*.001}),"ms");
        }
        ArtLevel(panel,Ui("大小"),5,100,item.Scale,v=>Modify(item with{Scale=v}));
        ArtLevel(panel,Ui("不透明度"),0,100,item.Opacity,v=>Modify(item with{Opacity=v}));
        int max=(int)Math.Min(6000,(Edit.Duration-item.Start)/9000);
        if(max>=2)ArtLevel(panel,Ui("时长"),1,max,(int)Math.Clamp(item.Length/9000,1,max),v=>Modify(item with{Length=v*9000L}),"×0.1s");
        var sound=SelectBox(Ui("标题音效"),TitleSounds,(int)art.Sound);
        sound.SelectionChanged+=(_,_)=>{if(sound.SelectedIndex>=0)Save(art with{Sound=(TitleSound)sound.SelectedIndex,
            Volume=art.Volume==0?48:art.Volume});};
        panel.Children.Add(sound);
        if(art.Sound!=TitleSound.None)
            ArtLevel(panel,Ui("音量"),0,100,art.Volume,v=>Save(art with{Volume=v}));
        LayerAnimationControls(panel,item,Modify);
        Pair(panel,Ui("导出模板"),Ui("导出 HTML"),()=>_=ExportDesigns(new(card.Detail,[TitlePart.Capture(item,item.Start)])),()=>_=SaveMotion(card));
        Pair(panel,Ui("我的模板"),Ui("移除动效"),()=>OpenStudio(2),DeleteFocused);
    }

    private async Task Workshop(MotionCard? card,LayerClip? placement,TitlePackage? original=null)
    {
        if(_dialog)return;
        _dialog=true;
        if(Ready)PausePlayback();
        var timer=DispatcherQueue.CreateTimer();timer.Interval=TimeSpan.FromMilliseconds(16);
        try
        {
            var design=card?.Art??new TitleArt("studio",[
                new(TitleShape.Box,"",Width:.55,Height:.176,Color:0x151619,Radius:.18,Entrance:TitleEntrance.Wipe),
                new(TitleShape.Text,card?.Title??Ui("输入标题"),Width:.46,Height:.108,Delay:.12)]);
            int index=Math.Max(0,Array.FindIndex(design.Layers.ToArray(),n=>n.Kind==TitleShape.Text));
            double ratio=design.Aspect>0?design.Aspect:16d/9;
            if(design.Aspect==0&&Ready)
            {
                var dimensions=EditorMedia.Size(Edit,_assets,720);
                ratio=dimensions.Width/(double)dimensions.Height;
            }
            double w=Math.Min(464,ratio*262),h=w/ratio;
            var host=Matrix([-1,18,253]);
            var left=Put(host,Rail(9,true));var side=Rail(7,true);
            var inspector=Put(host,new ScrollViewer{Content=side,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                HorizontalScrollMode=ScrollMode.Disabled,MaxHeight=Math.Clamp(_root.ActualHeight-225,273,506)},2);
            var title=InlineText(original?.Name??(card?.Detail.Length is >0 and <=64?card.Detail:Ui("我的标题")),Ui("模板名称"));title.MaxLength=64;
            left.Children.Add(title);
            var stage=new TitleStage(design,864);stage.Load(ratio);
            var board=new Canvas{Width=w,Height=h,Background=ColorOf(design.Sticker?0xDFE3E9u:0x262A30u),
                Clip=new RectangleGeometry{Rect=new(0,0,w,h)}};
            board.Children.Add(stage.Plane);stage.Plane.IsHitTestVisible=false;
            var outline=Tile(Blue,4);outline.Background=ColorOf(Blue,12);outline.BorderBrush=ColorOf(0x64B3FF);
            outline.BorderThickness=new Thickness(1.4);outline.IsHitTestVisible=false;board.Children.Add(outline);
            var mask=Tile(0x16181D,10);mask.Height=260;
            mask.Child=new Viewbox{Child=board,Stretch=Stretch.Uniform};left.Children.Add(mask);
            var playback=Matrix([60,-1,65]);left.Children.Add(playback);
            var seek=Put(playback,Slim(0,Math.Max(1,(int)Math.Round(design.Seconds*100)),(int)Math.Round(design.Poster*100)),1);
            var elapsed=Put(playback,Copy("",11.5,Sub,560),2);elapsed.HorizontalAlignment=HorizontalAlignment.Right;
            var label=Copy(Ui("播放"),11.4,Text,590);
            bool moving=false,still=true;
            double origin=0;long start=0;
            TitleNode Current()=>design.Layers[index];
            void Render()
            {
                stage.Replace(design,ratio);
                stage.Show(w,h,seek.Value/100,design.Seconds,still);
                elapsed.Text=(seek.Value/100).ToString("0.00")+" s";
                var n=Current();
                outline.Visibility=still?Visibility.Visible:Visibility.Collapsed;
                outline.Width=n.Width*w;outline.Height=n.Height*h;
                Canvas.SetLeft(outline,w*n.X-outline.Width*.5);Canvas.SetTop(outline,h*n.Y-outline.Height*.5);
                outline.RenderTransformOrigin=new(.5,.5);outline.RenderTransform=new RotateTransform{Angle=n.Angle};
            }
            void Stop(bool showLayers=true)
            {
                timer.Stop();label.Text=Ui("播放");still=showLayers;Render();
            }
            void Play()
            {
                if(timer.IsRunning){Stop(false);return;}
                origin=seek.Value>=seek.Maximum-1||still?0:seek.Value;start=Stopwatch.GetTimestamp();
                still=false;label.Text=Ui("暂停");timer.Start();
            }
            Put(playback,ActionKey(label,Ui("预览动画"),Play,54,26,Well,6));
            timer.Tick+=(_,_)=>
            {
                moving=true;
                seek.Value=Math.Min(seek.Maximum,origin+Stopwatch.GetElapsedTime(start).TotalSeconds*100);
                moving=false;
                if(seek.Value>=seek.Maximum){Stop(false);seek.Value=design.Poster*100;}
            };
            seek.ValueChanged+=(_,_)=>{if(!moving){timer.Stop();label.Text=Ui("播放");}still=false;Render();};
            var strip=Matrix([-1,37,37,37,37]);left.Children.Add(strip);
            var summary=Tip(Ui("拖动图层调整位置。在右侧编辑内容、颜色与动画。"));left.Children.Add(summary);
            ComboBox? chooser=null;
            void Select(int i){index=Math.Clamp(i,0,design.Layers.Count-1);Stop();Inspect();}
            void Change(TitleNode node)
            {
                design=design.Replace(index,node);Stop();
            }
            void Add(TitleNode node)
            {
                if(design.Layers.Count>=32){summary.Text=Ui("最多支持 32 个图层。");return;}
                design=design with{Layers=[..design.Layers,node]};Select(design.Layers.Count-1);
            }
            async Task Picture()
            {
                try
                {
                    var picker=new FileOpenPicker();WinRT.Interop.InitializeWithWindow.Initialize(picker,_hwnd);
                    foreach(var ext in new[]{".png",".jpg",".jpeg",".webp",".bmp"})picker.FileTypeFilter.Add(ext);
                    var file=await picker.PickSingleFileAsync();if(file==null)return;
                    var png=await TitleLibrary.Image(file.Path);
                    Add(new(TitleShape.Image,Width:.39,Height:.45,Png:png,Entrance:TitleEntrance.Pop));
                }
                catch(Exception ex){summary.Text=ex.Message;}
            }
            Button plus=null!;
            plus=Put(strip,Glyph("plus",Ui("添加图层"),()=>Menu(plus,NodeKinds.Take(8).Select((kind,i)=>
                (kind,(Action)(()=>
                {
                    if(i==1){_=Picture();return;}
                    Add(new((TitleShape)i,i==0?Ui("输入标题"):"",Width:i==0?.61:.38,Height:i==0?.14:i==4?.014:.36,
                        Color:i==0?0xffffffu:0xffcb58u,Entrance:i==0?TitleEntrance.Rise:TitleEntrance.Pop));
                })))),14,30,Sub),1);
            void Shift(int dir)
            {
                int to=index+dir;if(to<0||to>=design.Layers.Count)return;
                var items=design.Layers.ToArray();(items[index],items[to])=(items[to],items[index]);
                design=design with{Layers=items};Select(to);
            }
            Put(strip,Glyph("\uE74A",Ui("上移一层"),()=>Shift(1),14,30,Sub),2);
            Put(strip,Glyph("\uE74B",Ui("下移一层"),()=>Shift(-1),14,30,Sub),3);
            Put(strip,Glyph("trash",Ui("移除当前图层"),()=>
            {
                if(design.Layers.Count==1){summary.Text=Ui("至少保留一个图层。");return;}
                design=design with{Layers=design.Layers.Where((_,k)=>k!=index).ToArray()};Select(index);
            },14,30,Sub),4);
            void Inspect()
            {
                if(chooser!=null)strip.Children.Remove(chooser);
                var layers=SelectBox("",design.Layers.Select((n,i)=>(i+1)+"   "+(n.Kind==TitleShape.Text?n.Text:NodeKinds[(int)n.Kind])).ToArray(),index);
                layers.Header=null;chooser=Put(strip,layers);
                layers.SelectionChanged+=(_,_)=>{if(layers.IsLoaded&&layers.SelectedIndex>=0&&layers.SelectedIndex!=index)Select(layers.SelectedIndex);};
                side.Children.Clear();
                var node=Current();
                side.Children.Add(SectionLabel(Ui("图层  ·  ")+NodeKinds[(int)node.Kind]));
                if(node.Kind==TitleShape.Text)
                {
                    var field=InlineText(node.Text,Ui("输入文字"));field.MaxLength=160;field.AcceptsReturn=true;field.TextWrapping=TextWrapping.Wrap;
                    field.TextChanged+=(_,_)=>Change(Current() with{Text=field.Text.Replace('\r','\n')});
                    side.Children.Add(field);
                    string[] fonts=["Microsoft YaHei UI","DengXian","KaiTi","SimSun","Segoe UI","Consolas","Georgia","Arial"];
                    var type=SelectBox(Ui("字体"),fonts,Array.IndexOf(fonts,node.Font));
                    type.SelectionChanged+=(_,_)=>{if(type.SelectedIndex>=0)Change(Current() with{Font=fonts[type.SelectedIndex]});};
                    side.Children.Add(type);
                    ArtLevel(side,Ui("字重"),100,900,node.Weight,v=>Change(Current() with{Weight=v}),"",false);
                }
                if(node.Kind!=TitleShape.Image)
                {
                    var palette=Matrix([-1,-1,-1,-1,-1,-1,84]);side.Children.Add(palette);
                    var custom=Put(palette,InlineText(node.Color.ToString("X6"),"HEX"),6);custom.MaxLength=7;
                    uint[] chips=[0xffffff,0x151619,0xe44e37,0xffd54c,0x27b483,0x2267dd];
                    for(int k=0;k<chips.Length;k++)
                    {
                        var chip=chips[k];var dot=Tile(chip,10);dot.Width=dot.Height=18;dot.BorderBrush=ColorOf(Faint);dot.BorderThickness=new Thickness(.8);
                        Put(palette,ActionKey(dot,"#"+chip.ToString("X6"),()=>{custom.Text=chip.ToString("X6");Change(Current() with{Color=chip});},0,24),k);
                    }
                    custom.TextChanged+=(_,_)=>{if(custom.Text.TrimStart('#').Length==6&&uint.TryParse(custom.Text.TrimStart('#'),NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture,out var ink))Change(Current() with{Color=ink});};
                }
                void Measure(string name,double value,Func<TitleNode,double,TitleNode> modify,int min=0,int max=100)=>
                    ArtLevel(side,name,min,max,(int)Math.Round(value*100),v=>Change(modify(Current(),v*.01)),"%",false);
                Measure(Ui("位置 X"),node.X,(n,x)=>n with{X=x});
                Measure(Ui("位置 Y"),node.Y,(n,x)=>n with{Y=x});
                Measure(Ui("宽度"),node.Width,(n,x)=>n with{Width=x},1);
                Measure(Ui("高度"),node.Height,(n,x)=>n with{Height=x},1);
                Measure(Ui("不透明度"),node.Opacity,(n,x)=>n with{Opacity=x});
                ArtLevel(side,Ui("旋转"),-180,180,(int)node.Angle,v=>Change(Current() with{Angle=v}),"°",false);
                if(node.Kind is TitleShape.Box or TitleShape.Icon)Measure(Ui("圆角"),node.Radius,(n,x)=>n with{Radius=x},0,50);
                if(node.Kind is TitleShape.Icon or TitleShape.Arrow)Measure(Ui("线宽"),node.Stroke,(n,x)=>n with{Stroke=x},1,25);
                if(node.Kind==TitleShape.Arrow)
                {
                    Measure(Ui("弧度"),node.Bend,(n,x)=>n with{Bend=x},-100);
                    Measure(Ui("起点 X"),node.StartX,(n,x)=>n with{StartX=x});Measure(Ui("起点 Y"),node.StartY,(n,x)=>n with{StartY=x});
                    Measure(Ui("终点 X"),node.EndX,(n,x)=>n with{EndX=x});Measure(Ui("终点 Y"),node.EndY,(n,x)=>n with{EndY=x});
                }
                var anim=SelectBox(Ui("入场方式"),TitleEntries,(int)node.Entrance);
                anim.SelectionChanged+=(_,_)=>{if(anim.SelectedIndex>=0)Change(Current() with{Entrance=(TitleEntrance)anim.SelectedIndex});};
                side.Children.Add(anim);
                ArtLevel(side,Ui("延迟"),0,(int)Math.Round(design.Seconds*1000),(int)(node.Delay*1000),v=>Change(Current() with{Delay=v*.001}),"ms",false);
                ArtLevel(side,Ui("入场"),0,4000,(int)(node.Enter*1000),v=>Change(Current() with{Enter=v*.001}),"ms",false);
                ArtLevel(side,Ui("退场"),0,4000,(int)(node.Exit*1000),v=>Change(Current() with{Exit=v*.001}),"ms",false);
                var loop=SelectBox(Ui("持续动效"),TitleLoops,(int)node.Loop);
                loop.SelectionChanged+=(_,_)=>{if(loop.SelectedIndex>=0)Change(Current() with{Loop=(TitleLoop)loop.SelectedIndex});};
                side.Children.Add(loop);
                side.Children.Add(Line());side.Children.Add(SectionLabel(Ui("整个模板")));
                ArtLevel(side,Ui("时长"),2,Math.Max(150,(int)(design.Seconds*10)),(int)(design.Seconds*10),v=>
                {
                    design=design with{Seconds=v*.1,Poster=Math.Min(design.Poster,v*.06)};seek.Maximum=v*10;Stop();
                },"×0.1s",false);
                var sound=SelectBox(Ui("音效"),TitleSounds,(int)design.Sound);
                sound.SelectionChanged+=(_,_)=>{if(sound.SelectedIndex>=0)design=design with{Sound=(TitleSound)sound.SelectedIndex};};
                side.Children.Add(sound);
                ArtLevel(side,Ui("音量"),0,100,design.Volume,v=>design=design with{Volume=v},"%",false);
                Pair(side,Ui("复制图层"),Ui("设为封面"),()=>Add(Current() with{X=Math.Min(1,Current().X+.04),Y=Math.Min(1,Current().Y+.04)}),
                    ()=>{design=design with{Poster=Math.Min(design.Seconds,seek.Value/100)};summary.Text=Ui("已设定封面帧。");});
            }

            uint? dragging=null;double dx=0,dy=0;
            board.PointerPressed+=(_,e)=>
            {
                var pointer=e.GetCurrentPoint(board);if(!pointer.Properties.IsLeftButtonPressed)return;
                double x=pointer.Position.X/w,y=pointer.Position.Y/h;
                for(int i=design.Layers.Count-1;i>=0;i--)
                {
                    var n=design.Layers[i];
                    if(Math.Abs(n.X-x)>n.Width/2||Math.Abs(n.Y-y)>n.Height/2)continue;
                    if(!board.CapturePointer(e.Pointer))break;
                    dragging=e.Pointer.PointerId;dx=n.X-x;dy=n.Y-y;Select(i);e.Handled=true;break;
                }
            };
            board.PointerMoved+=(_,e)=>
            {
                if(dragging!=e.Pointer.PointerId)return;
                var p=e.GetCurrentPoint(board);if(!p.Properties.IsLeftButtonPressed){board.ReleasePointerCapture(e.Pointer);return;}
                Change(Current() with{X=Math.Clamp(p.Position.X/w+dx,0,1),Y=Math.Clamp(p.Position.Y/h+dy,0,1)});e.Handled=true;
            };
            board.PointerReleased+=(_,e)=>{if(dragging==e.Pointer.PointerId)board.ReleasePointerCapture(e.Pointer);};
            board.PointerCaptureLost+=(_,_)=>{dragging=null;Inspect();};
            Inspect();Render();
            var dialog=new ContentDialog
            {
                XamlRoot=_root.XamlRoot,Title=Ui("标题工坊"),Content=host,CloseButtonText=Ui("取消"),
                PrimaryButtonText=placement==null?Ui("存入我的模板"):Ui("应用到此片段"),
                SecondaryButtonText=placement==null?(Ready?Ui("放入时间线"):""):Ui("另存模板")
            };
            dialog.Resources["ContentDialogMaxWidth"]=870d;
            dialog.Resources["ContentDialogMaxHeight"]=Math.Clamp(_root.ActualHeight-20,430,700);
            var pending=dialog.ShowAsync();
#if BAICUT_DIAGNOSTICS
            if(Program.EditorCheck is {} dir&&File.Exists(Path.Combine(dir,"studio35.bench")))
            {
                await Task.Delay(360);
                await Inspection.SaveAsync(host,dir,"workshop");dialog.Hide();
            }
#endif
            var result=await pending;timer.Stop();
            if(result==ContentDialogResult.None)return;
            var name=string.IsNullOrWhiteSpace(title.Text)?Ui("我的标题"):title.Text.Trim();
            var changed=design.Card(name);changed.Validate();
            var basis=original??TitlePackage.From(changed);
            var book=basis with{Name=name,Parts=[basis.Parts[0] with{Card=changed,Length=(long)Math.Round(design.Seconds*90000)}]};
            if(placement!=null&&result==ContentDialogResult.Primary)
            {
                long length=card?.Art?.Seconds==design.Seconds?placement.Length:Math.Min(Edit.Duration-placement.Start,book.Parts[0].Length);
                if(Edit.Layers.Contains(placement))
                {
                    _chosenLayer=placement.Id;
                    Modify(placement with{Card=changed,Length=length});
                }
            }
            else if(placement==null&&result==ContentDialogResult.Secondary)
            {
                _dialog=false;await PlaceTitle(book,_standalone);
            }
            else
            {
                await Task.Run(()=>TitleLibrary.Save(book));OpenStudio(2);Notify(Ui("模板已保存，可在「我的模板」里改编或导出。"));
            }
        }
        catch(Exception ex){Notify(ex.Message);}
        finally{timer.Stop();_dialog=false;}
    }
}
