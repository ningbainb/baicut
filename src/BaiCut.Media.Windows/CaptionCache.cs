using BaiCut.Core;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace BaiCut.Media.Windows;

public static partial class CaptionRenderer
{
    // Key by visual content, not time or clip identity. Retiming or splitting a
    // subtitle reuses the glyphs. The cache dies with the editor, never with media.
    private sealed record TileKey(CaptureSize Size, ClipText? Title, SubtitleLook? Style, string Text, string Secondary);
    private sealed record EncodedTile(TileKey Key,FrameRect Box,byte[] Bytes);
    private static readonly Lock TileLock = new();
    private static readonly LinkedList<EncodedTile> Tiles = new();
    private static readonly Dictionary<TileKey,LinkedListNode<EncodedTile>> TileIndex = [];
    private static int _tileBytes;
    private const int TileBudget = 12 * 1024 * 1024;

    private static async Task<(StorageFile File,FrameRect Box)> RenderTile(TileKey key, Func<CaptionFrame> draw,
        BitmapAlphaMode alpha, List<string> temps, CancellationToken token)
    {
        EncodedTile? image=null;
        lock (TileLock)
        {
            if (TileIndex.TryGetValue(key,out var node))
            {
                Tiles.Remove(node); Tiles.AddFirst(node); image=node.Value;
            }
        }
        if(image==null)
        {
            var frame=await Task.Run(draw,token);
            using var memory=new MemoryStream();
            using var stream=memory.AsRandomAccessStream();
            var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8,alpha,(uint)frame.Box.Width,(uint)frame.Box.Height,96,96,frame.Bgra);
            await encoder.FlushAsync();
            token.ThrowIfCancellationRequested();
            image=new(key,frame.Box,memory.ToArray());
            lock(TileLock)
            {
                if(image.Bytes.Length<=TileBudget && !TileIndex.ContainsKey(key))
                {
                    _tileBytes+=image.Bytes.Length;
                    TileIndex.Add(key,Tiles.AddFirst(image));
                    while((_tileBytes>TileBudget || Tiles.Count>512) && Tiles.Last is { } old)
                    {
                        _tileBytes-=old.Value.Bytes.Length;
                        TileIndex.Remove(old.Value.Key);
                        Tiles.RemoveLast();
                    }
                }
            }
        }
        string path=Path.Combine(Path.GetTempPath(),$"BaiCut-{Guid.NewGuid():N}.png");
        await using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,true))
        {
            temps.Add(path);
            await output.WriteAsync(image.Bytes,token);
        }
        return (await StorageFile.GetFileFromPathAsync(path),image.Box);
    }
}
