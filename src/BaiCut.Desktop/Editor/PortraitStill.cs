using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static Grid BackgroundPicker(PortraitBackground current,Action<PortraitBackground> select)
    {
        var row=Matrix([-1,-1,-1]);
        row.ColumnSpacing=3;
        string[] labels=[Ui("原背景"),Ui("AI 抠图"),Ui("背景虚化")];
        for(int i=0;i<labels.Length;i++)
        {
            var mode=(PortraitBackground)i;
            bool on=mode==current;
            var key=ActionKey(Copy(labels[i],12,on?Blue:Text,on?(ushort)640:(ushort)500),
                Ui("人像背景 · ")+labels[i],()=>{if(!on)select(mode);},0,32,on?Tint:Well,8);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(key,on?Ui("已选择"):Ui("未选择"));
            Put(row,key,i);
        }
        return row;
    }

    // Decode one small still only when a treatment is requested. A dialog
    // reuses the buffer while the user drags, reframes or changes strength.
    private sealed class PortraitStill : IDisposable
    {
        private PortraitProcessor? _model;
        private byte[]? _source,_target;
        private int _w,_h;
        private WriteableBitmap? _image;
        internal async Task<WriteableBitmap> Render(IRandomAccessStream thumb,PortraitStyle style)
        {
            if(_source==null)
            {
                thumb.Seek(0);
                var decoder=await BitmapDecoder.CreateAsync(thumb);
                double scale=Math.Min(1,800d/Math.Max(decoder.PixelWidth,decoder.PixelHeight));
                _w=Math.Max(1,(int)Math.Round(scale*decoder.PixelWidth));
                _h=Math.Max(1,(int)Math.Round(scale*decoder.PixelHeight));
                var pixels=await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,
                    new BitmapTransform{ScaledWidth=(uint)_w,ScaledHeight=(uint)_h},
                    ExifOrientationMode.IgnoreExifOrientation,ColorManagementMode.DoNotColorManage);
                _source=pixels.DetachPixelData();
                _target=new byte[_source.Length];
            }
            await Task.Run(()=>(_model??=new()).Process(_source,_w,_h,_target!,style.Background,style.BlurAmount));
            _image??=new WriteableBitmap(_w,_h);
            using(var stream=_image.PixelBuffer.AsStream())stream.Write(_target!);
            _image.Invalidate();
            return _image;
        }

        public void Dispose()=>_model?.Dispose();
    }
}
