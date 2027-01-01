using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Dictionary<Guid,VideoAsset> _proxies=[];
    private readonly Dictionary<Guid,Task<VideoAsset?>> _conversions=[];
    private readonly SemaphoreSlim _proxyGate=new(1,1);
    private CancellationTokenSource _proxyLifetime=new();
    private readonly Microsoft.UI.Xaml.Controls.Border _proxyLabel=Tile(White,15);
    private bool _proxyRefresh,_awaitingUhd,_bypassProxyWait;

    private async Task ShowUhdCover(VideoAsset asset,int generation,Task<VideoAsset?> pending,bool protectedFrame)
    {
        // A shell thumbnail does not run a second full-size decode graph.
        // Play or seek can interrupt preparation at any time.
        if(!protectedFrame)
        {
            try
            {
                var file=await Windows.Storage.StorageFile.GetFileFromPathAsync(asset.Path);
                using var image=await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.VideosView,480);
                if(image!=null && image.Type==Windows.Storage.FileProperties.ThumbnailType.Image)
                {
                    var bitmap=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage {DecodePixelWidth=480};
                    await bitmap.SetSourceAsync(image);
                    if(!_closed && _revision==generation && _awaitingUhd)_still.Source=bitmap;
                }
            }
            catch(Exception){ }
        }
        if(await pending==null && !_closed && generation==_revision && _awaitingUhd)
            await RebuildPreview();
    }

    private void ResetProxies()
    {
        _originalFrames?.Dispose();_originalFrames=null;
        _angleUnavailable=false;
        _proxyLifetime.Cancel();_proxyLifetime.Dispose();
        if(!_closed)_proxyLifetime=new();
        _conversions.Clear();_bypassProxyWait=_awaitingUhd=false;
        foreach(var copy in _proxies.Values)_=PreviewProxy.RemoveAsync(copy.Path);
        _proxies.Clear(); _proxyRefresh=false;
    }

    private Task<VideoAsset?>? QueueProxy(VideoAsset source)
    {
        if(_quality!=720 || _closed || _compareOriginal || !PreviewProxy.Eligible(source))return null;
        if(_conversions.TryGetValue(source.Id,out var current))return current;
        if(_conversions.Count>=2)return null;
        var task=CreateProxy(source,_proxyLifetime.Token);
        _conversions.Add(source.Id,task);
        return task;
    }

    private async Task<VideoAsset?> CreateProxy(VideoAsset source,CancellationToken token)
    {
        try
        {
            await _proxyGate.WaitAsync(token);
            VideoAsset? asset;
            try
            {
                while (_exportCancel!=null) await Task.Delay(300, token);
                asset=await Task.Run(()=>PreviewProxy.BuildAsync(source,token),token);
            }
            finally {_proxyGate.Release();}
            if(asset==null)return null;
            if(_closed || token.IsCancellationRequested || _assets.GetValueOrDefault(source.Id)!=source)
            { _=PreviewProxy.RemoveAsync(asset.Path); return null; }
            _proxies[source.Id]=asset;
            Program.Trace("UHD preview ready");
            if(!_proxyRefresh)
            {
                _proxyRefresh=true;
                _=ApplyProxyAtRest(token);
            }
            return asset;
        }
        catch(OperationCanceledException){return null;}
        catch(Exception error){Program.Trace("UHD preview fallback: "+error.GetType().Name);return null;}
    }

    private async Task ApplyProxyAtRest(CancellationToken token)
    {
        try
        {
            // Never interrupt active playback, dragging or user input.
            do {await Task.Delay(220,token);}
            while(!_closed && (_opening || _loading || _clock.IsRunning || Playing || _scrubPointer!=null ||
                _hoverPending || _dialog || _take!=null));
            if(!_closed && Ready && _quality==720 && !_compareOriginal)
                await RebuildPreview();
        }
        catch(OperationCanceledException) { }
        finally {if(!token.IsCancellationRequested)_proxyRefresh=false;}
    }
}
