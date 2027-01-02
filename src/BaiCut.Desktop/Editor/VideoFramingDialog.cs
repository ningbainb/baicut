using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // One source thumbnail, one undo transaction. Moving the photo inside the
    // aperture never changes the clip placement or rebuilds a playback pipeline.
    private async Task EditVideoFraming(LayerClip layer)
    {
        if (!Ready||_dialog||layer.Kind!=LayerType.Video||!_tracks.TryGetValue(layer.MediaId,out var media))return;
        PausePlayback();
        _dialog=true;
        var initial=Edit;
        try
        {
            const double width=416,height=202;
            var pixels=new CaptureSize(1120,840).Fit(media.Width,media.Height,false);
            long at=Math.Clamp(_position-layer.Start,0,Math.Max(0,layer.Length-1))+layer.Offset;
            var input=media.VideoOnly();
            using var thumb=await input.GetThumbnailAsync(EditSession.Time(Math.Min(at,media.Duration-1)),
                pixels.Width,pixels.Height,VideoFramePrecision.NearestFrame);
            var bitmap=new BitmapImage();
            await bitmap.SetSourceAsync(thumb);
            if(_closed||initial!=Edit)return;
            var body=Rail(8,true);
            body.Width=width;
            body.Background=ColorOf(_night?0x2c2c2cu:0xfafafau);
            var baseColor=EditorMedia.Swatches[Edit.Look.Background];
            var gradient=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,1)};
            gradient.GradientStops.Add(new GradientStop{Color=Paint(baseColor.Start),Offset=0});
            gradient.GradientStops.Add(new GradientStop{Color=Paint(baseColor.End),Offset=1});
            var viewport=new Canvas{Width=width,Height=height,Background=gradient};
            var sceneImage=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
            var sceneSize=EditorMedia.Size(initial,_assets,1080);
            var sceneBox=new CaptureSize((int)width,(int)height).Fit(sceneSize.Width,sceneSize.Height);
            var sceneAt=Math.Min(_position,initial.Duration-1);
            bool compose=false,requesting=false;
            viewport.Children.Add(sceneImage);
            var face=new PortraitView(bitmap);
            viewport.Children.Add(face.Visual);
            var outer=new Grid{CornerRadius=new(14),Width=width,Height=height};
            outer.Children.Add(viewport);
            body.Children.Add(outer);
            var shapes=new Grid();body.Children.Add(shapes);
            var view=layer.Framing??VideoFraming.Default;
            var style=layer.Portrait??new PortraitStyle();
            bool masked=layer.Portrait!=null;
            double fx=view.X*.01,fy=view.Y*.01,rangeX=0,rangeY=0;
            int zoom=view.Zoom;
            var controls=Rail(2,true);
            var treatment=new Grid();
            body.Children.Add(treatment);
            using var snapshot=new PortraitStill();
            bool closing=false,matteReady=true;
            Task rendering=Task.CompletedTask;
            int revision=0;
            var lastShown=PortraitBackground.Original;
            void RefreshMatte()
            {
                int request=++revision;
                var next=style;
                bool active=masked&&style.Background!=PortraitBackground.Original;
                bool hadImage=matteReady && face.Visual.Visibility==Visibility.Visible;
                matteReady=!active;
                if(!active){lastShown=PortraitBackground.Original;face.Picture(bitmap);face.Visual.Visibility=Visibility.Visible;return;}
                if(!hadImage||next.Background==PortraitBackground.Cutout||next.Background!=lastShown)
                    face.Visual.Visibility=Visibility.Collapsed;
                rendering=ShowMatte(rendering);
                async Task ShowMatte(Task prior)
                {
                    try
                    {
                        await Task.Delay(65);
                        await prior;
                        if(closing||request!=revision)return;
                        var image=await snapshot.Render(thumb,next);
                        if(closing||request!=revision)return;
                        lastShown=next.Background;
                        face.Picture(image);face.Visual.Visibility=Visibility.Visible;
                        matteReady=true;
                    }
                    catch(Exception ex)
                    {
                        if(!closing&&request==revision)
                        {
                            face.Visual.Visibility=Visibility.Collapsed;
                            Notify(Ui("人像处理失败。")+ex.Message);
                        }
                    }
                }
            }
            var tools=Matrix([-1,82,64,64]);
            var hint=Copy(Ui("拖动取景，滚轮缩放"),12,Sub);
            Put(tools,hint);
            Button mirror=null!,context=null!;
            mirror=Put(tools,Word(Ui("镜像"),Ui("切换人像镜像"),()=>{
                style=style with{Mirror=!style.Mirror};Redraw();
            },60,fill:Well),2);
            context=Put(tools,Word(Ui("看构图"),Ui("对照当前主画面预览人像"),()=>_=ToggleScene(),78,fill:Tint),1);
            body.Children.Add(tools);
            async Task ToggleScene()
            {
                if(requesting)return;
                try
                {
                    if(!compose && sceneImage.Source==null)
                    {
                        requesting=true;context.IsEnabled=false;
                        hint.Text=Ui("正在读取当前帧…");
                        // One paused main frame, taken only when the user asks.
                        // Neither dragging nor a style change fetches another frame.
                        var point=initial.Map.Resolve(sceneAt)!.Value;
                        var source=_assets[point.SourceId];
                        var cut=EditorMedia.RunAt(initial,sceneAt);
                        var run=source.Original(cut,initial.Look,EditorMedia.LensFor(initial,_assets,cut));
                        var area=initial.Look.Frame(new(sceneBox.Width,sceneBox.Height),source.Width,source.Height);
                        using var frozen=await run.GetThumbnailAsync(EditSession.Time(point.Ticks-cut.Start),
                            Math.Max(2,area.Width*2),Math.Max(2,area.Height*2),VideoFramePrecision.NearestFrame);
                        var image=new BitmapImage();
                        await image.SetSourceAsync(frozen);
                        if(_closed||initial!=Edit)return;
                        sceneImage.Source=image;
                        sceneImage.Width=area.Width;sceneImage.Height=area.Height;
                        Canvas.SetLeft(sceneImage,sceneBox.X+area.X);Canvas.SetTop(sceneImage,sceneBox.Y+area.Y);
                    }
                    compose=!compose;
                    Redraw();
                }
                catch(Exception){hint.Text=Ui("主画面暂不可用");}
                finally{requesting=false;context.IsEnabled=true;}
            }
            void Redraw()
            {
                var ratio=(double)media.Width/media.Height;
                double aspect=masked?style.Aspect(ratio):ratio;
                double h=Math.Min(height-42,(width-46)/aspect),w=h*aspect;
                double unit=Math.Min(w,h)/300d;
                double x0=(width-w)*.5,y0=(height-h)*.5;
                if(compose)
                {
                    // Keep the screen, safe margin and camera on the same scale.
                    var canvas=new CaptureSize(sceneBox.Width,sceneBox.Height);
                    var placed=masked?style.Layout(layer,canvas.Width,canvas.Height,media.Width,media.Height,PortraitZoom):default;
                    if(masked)
                    {
                        w=placed.Width;h=placed.Height;
                        x0=sceneBox.X+placed.X;y0=sceneBox.Y+placed.Y;
                    }
                    else
                    {
                        var rect=media.Frame(layer with{Portrait=null},canvas);
                        w=rect.Width;h=rect.Height;x0=sceneBox.X+rect.X;y0=sceneBox.Y+rect.Y;
                    }
                    unit=Math.Min(canvas.Width,canvas.Height)/1080d;
                }
                sceneImage.Visibility=compose?Visibility.Visible:Visibility.Collapsed;
                face.Visual.Opacity=compose?layer.Opacity*.01:1;
                context.Content=Copy(compose?Ui("看人像"):Ui("看构图"),12,Blue,590);
                hint.Text=compose?Ui("主画面与当前人像"):Ui("拖动取景，滚轮缩放");
                double uw=1/(zoom*.01),vh=uw;
                if(masked&&style.Shape!=PortraitShape.Frameless)
                {
                    double scale=Math.Max(w/media.Width,h/media.Height)*1.01*zoom*.01;
                    uw=w/(media.Width*scale);vh=h/(media.Height*scale);
                }
                rangeX=w*(1/uw-1);rangeY=h*(1/vh-1);
                double u=(1-uw)*fx,v=(1-vh)*fy;
                bool flip=masked&&style.Mirror;
                var pose=new PortraitFrame(0,0,w,h,masked?Math.Min(w,h)*style.Corner:0,
                    masked?style.VisibleBorder*unit:0,14*unit,8*unit,masked?style.VisibleShadow*.01:0,
                    flip?1-u:u,v,flip?-uw:uw,vh,0,0);
                face.Draw(pose);
                Canvas.SetLeft(face.Visual,x0);
                Canvas.SetTop(face.Visual,y0);
                mirror.Visibility=masked?Visibility.Visible:Visibility.Collapsed;
                mirror.Background=ColorOf(flip?Tint:Well);
                mirror.Content=Copy(flip?Ui("已镜像"):Ui("镜像"),12,flip?Blue:Text,580);
                controls.Visibility=masked?Visibility.Visible:Visibility.Collapsed;
            }
            Slider Knob(StackPanel host,string title,int min,int max,int value,string suffix,Action<int> change)
            {
                var row=Matrix([88,-1,56]);
                row.Height=34;
                Put(row,Copy(title,12.5,Text,540));
                var slider=Put(row,new Slider{Minimum=min,Maximum=max,Value=value,StepFrequency=1,
                    IsThumbToolTipEnabled=false,VerticalAlignment=VerticalAlignment.Center},1);
                AutomationProperties.SetName(slider,title);
                var read=Put(row,Copy(value+suffix,12,Sub,550),2);
                read.HorizontalAlignment=HorizontalAlignment.Right;
                slider.ValueChanged+=(_,e)=>{
                    int next=(int)Math.Round(e.NewValue);
                    read.Text=next+suffix;
                    change(next);Redraw();
                };
                host.Children.Add(row);
                return slider;
            }
            var scaleKnob=Knob(body,Ui("框内缩放"),100,400,zoom,"%",v=>zoom=v);
            void Reset(){fx=fy=.5;scaleKnob.Value=100;zoom=100;Redraw();}
            Put(tools,Word(Ui("复位"),Ui("还原框内取景"),Reset,60,fill:Well),3);
            body.Children.Add(controls);
            Knob(controls,Ui("圆角"),0,100,style.Roundness,"%",v=>style=style with {Roundness=v});
            Knob(controls,Ui("白色描边"),0,18,style.Border," px",v=>style=style with {Border=v});
            Knob(controls,Ui("阴影"),0,100,style.Shadow,"%",v=>style=style with {Shadow=v});
            var linkKnob=Knob(controls,Ui("主画面放大时"),10,200,style.DuringZoom,"%",v=>style=style with {DuringZoom=v});
            Knob(controls,Ui("虚化强度"),1,100,style.BlurAmount,"%",v=>{
                style=style with{BlurAmount=v};RefreshMatte();
            });
            void Choices()
            {
                shapes.Children.Clear();
                shapes.Children.Add(PortraitChoices(masked?style.Shape:null,choice=>{
                    masked=choice.HasValue||style.Background!=PortraitBackground.Original;
                    if(masked)style=style with{Shape=choice??PortraitShape.Frameless};
                    Choices();Redraw();
                },false));
                treatment.Children.Clear();
                treatment.Children.Add(BackgroundPicker(masked?style.Background:PortraitBackground.Original,mode=>{
                    if(!masked)style=style with{Shape=PortraitShape.Frameless,DuringZoom=100};
                    masked=mode!=PortraitBackground.Original||style.Shape!=PortraitShape.Frameless;
                    style=style with{Background=mode};
                    linkKnob.Value=style.DuringZoom;
                    Choices();Redraw();
                }));
                controls.Children[0].Visibility=style.Shape is PortraitShape.Circle or PortraitShape.Frameless?Visibility.Collapsed:Visibility.Visible;
                controls.Children[1].Visibility=controls.Children[2].Visibility=
                    style.Background==PortraitBackground.Cutout||style.Shape==PortraitShape.Frameless?Visibility.Collapsed:Visibility.Visible;
                controls.Children[4].Visibility=style.Background==PortraitBackground.Blur?Visibility.Visible:Visibility.Collapsed;
                RefreshMatte();
            }
            Choices();
            viewport.PointerWheelChanged+=(_,e)=>{
                scaleKnob.Value=Math.Clamp(scaleKnob.Value+e.GetCurrentPoint(viewport).Properties.MouseWheelDelta/12d,100,400);
                e.Handled=true;
            };
            uint? pointer=null;
            double anchorX=0,anchorY=0,startX=0,startY=0;
            viewport.PointerPressed+=(_,e)=>{
                var pt=e.GetCurrentPoint(viewport);
                if(pointer!=null||!pt.Properties.IsLeftButtonPressed||!viewport.CapturePointer(e.Pointer))return;
                pointer=e.Pointer.PointerId;anchorX=pt.Position.X;anchorY=pt.Position.Y;startX=fx;startY=fy;
                e.Handled=true;
            };
            viewport.PointerMoved+=(_,e)=>{
                if(pointer!=e.Pointer.PointerId)return;
                var pt=e.GetCurrentPoint(viewport);
                if(!pt.Properties.IsLeftButtonPressed){viewport.ReleasePointerCapture(e.Pointer);pointer=null;return;}
                if(rangeX>.01)fx=Math.Clamp(startX-(pt.Position.X-anchorX)/rangeX,0,1);
                if(rangeY>.01)fy=Math.Clamp(startY-(pt.Position.Y-anchorY)/rangeY,0,1);
                Redraw();e.Handled=true;
            };
            viewport.PointerReleased+=(_,e)=>{if(pointer==e.Pointer.PointerId){pointer=null;viewport.ReleasePointerCapture(e.Pointer);}};
            viewport.PointerCaptureLost+=(_,_)=>pointer=null;
            viewport.PointerCanceled+=(_,_)=>pointer=null;
            viewport.DoubleTapped+=(_,_)=>Reset();
            Redraw();
            var dialog=new ContentDialog{Title=Ui("画中画取景"),XamlRoot=_root.XamlRoot,Content=body,
                RequestedTheme=_night?ElementTheme.Dark:ElementTheme.Light,
                PrimaryButtonText=Ui("应用"),CloseButtonText=Ui("取消"),DefaultButton=ContentDialogButton.Primary};
            var shown=dialog.ShowAsync();
#if BAICUT_DIAGNOSTICS
            if(Program.Inspect is {} folder&&File.Exists(Path.Combine(folder,"dialog.bench")))
            {
                try
                {
                    await rendering;
                    if(!matteReady)throw new InvalidOperationException("No portrait matte for inspector.");
                    await Task.Delay(330);await Inspection.SaveAsync(body,folder,"portrait-dialog",832);
                    await ToggleScene();
                    if(!compose)throw new InvalidOperationException("Cannot compose the portrait preview.");
                    await Task.Delay(180);await Inspection.SaveAsync(body,folder,"portrait-layout",832);
                }
                finally{dialog.Hide();}
            }
#endif
            ContentDialogResult choice;
            try{choice=await shown;}
            finally
            {
                closing=true;
                await rendering;
            }
            if(choice!=ContentDialogResult.Primary||!Ready||Edit!=initial)return;
            if(!matteReady && masked && style.Background!=PortraitBackground.Original)
            {
                // Applying immediately after a slider change should still
                // validate the selected local model before committing.
                await snapshot.Render(thumb,style);
                if(!Ready||Edit!=initial)return;
            }
            int x=(int)Math.Round(fx*100),y=(int)Math.Round(fy*100);
            VideoFraming? result=zoom==100&&(!masked||x==50&&y==50)?null:new(zoom,x,y);
            if(_session!.SetLayer(layer with{Framing=result,Portrait=masked?style:null}))Changed(_position);
        }
        catch(Exception ex){if(Program.Inspect!=null)Program.Trace("Framing "+ex);Notify(Ui("无法调整取景。")+ex.Message);}
        finally{_dialog=false;}
    }
}
