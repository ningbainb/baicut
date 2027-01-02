using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;
using WinKey = Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // DogSC FolderArtwork.swift, v0.4.4. Keep both variants on the same palette.
    private static readonly (uint Main,uint Lip,uint Ink)[] FolderTints =
    [
        (0xa59af9,0xb5aafb,0x7361df),(0x7dbced,0x94cbf6,0x3283d4),
        (0xffcc78,0xffcd85,0xe69940),(0x7ed6c0,0x8cdcc7,0x2ea689),
        (0xf7a2af,0xfcb2bf,0xd06181),(0xb0bdcf,0xb7c4d6,0x73849f),
        (0xc5df8e,0xcde59c,0x7f9f46),(0xffab72,0xffb997,0xe77545)
    ];
    private static readonly string[] FolderIcons=["\uE768","\uE734","\uE8A5","\uE8B9","\uE714","\uE7C8","\uE8D2","\uE8D4"];

    private static LinearGradientBrush FolderPaint(uint a,uint b)
    {
        var gradient=new LinearGradientBrush { StartPoint=new(0,0),EndPoint=new(1,1) };
        gradient.GradientStops.Add(new GradientStop { Color=Paint(a),Offset=0 });
        gradient.GradientStops.Add(new GradientStop { Color=Paint(b),Offset=1 });
        return gradient;
    }

    private FrameworkElement FolderArt(int tint,int icon,ProjectEntry? cover=null)
    {
        var palette=FolderTints[tint];
        var art=new Canvas { Width=172,Height=111,HorizontalAlignment=HorizontalAlignment.Center,IsHitTestVisible=false };
        Border Shape(double x,double y,double width,double height,double radius,Brush brush)
        {
            var b=Tile(Paper,radius);
            b.Background=brush;b.Width=width;b.Height=height;
            return Pin(art,b,x,y);
        }
        var back=FolderPaint(palette.Main,palette.Ink);
        Shape(67,5,99,51,13,back);
        Shape(1,18,169,90,14,back);
        var image = Shape(24,5,87,75,8,ColorOf(0xFFFFFF));
        image.RenderTransform=new RotateTransform {Angle=-7,CenterX=40,CenterY=35};
        var print=Tile(palette.Ink,6);
        print.Margin=new Thickness(4);
        print.Child=Symbol("\uE768",20,0xFFFFFF);
        image.Child=print;
        if(cover!=null)
        {
            var pic=new Image {Stretch=Stretch.UniformToFill};
            print.Child=pic;
            _=GetCover(cover,pic,_catalogRevision);
        }
        var sheet=Shape(86,10,65,70,7,ColorOf(0xFFFFFF));
        sheet.RenderTransform=new RotateTransform {Angle=10,CenterX=24,CenterY=44};
        var lines=Rail(5,true); lines.Margin=new Thickness(9,10,8,0);
        foreach(var width in new[] {24,44,32,42})
        {
            var line=Tile(palette.Main,2);
            line.Width=width; line.Height=3;line.HorizontalAlignment=HorizontalAlignment.Left;
            lines.Children.Add(line);
        }
        sheet.Child=lines;
        var lip=Shape(1,32,169,77,14,FolderPaint(palette.Lip,palette.Main));
        lip.BorderBrush=ColorOf(0xFFFFFF,95); lip.BorderThickness=new Thickness(0,1,0,0);
        var sticker=Shape(65,49,42,42,14,ColorOf(0xFFFFFF,240));
        sticker.RenderTransform=new RotateTransform {Angle=-10,CenterX=21,CenterY=21};
        sticker.Child=Symbol(FolderIcons[icon],23,palette.Ink);
        return art;
    }

    private Button NewFolderTile()
    {
        var row=Rail(24);row.Margin=new Thickness(22,8,16,8);
        row.Children.Add(FolderArt(1,0));
        var words=Rail(6,true);words.VerticalAlignment=VerticalAlignment.Center;
        words.Children.Add(Copy(Ui("创建第一个文件夹"),15,Text,630));
        words.Children.Add(Copy(Ui("选个颜色和贴纸，拖入项目就能归类。"),12,Sub));
        row.Children.Add(words);
        var button=ActionKey(row,Ui("新建文件夹"),()=>_=EditCatalogGroup(),0,138,Chrome,13);
        button.HorizontalContentAlignment=HorizontalAlignment.Left;
        return button;
    }

    private Button GroupButton(ProjectGroup g,bool rail)
    {
        var members=_catalog.Entries.Where(e=>e.Group==g.Id).OrderByDescending(e=>e.Opened).ToArray();
        bool selected=_selectedCatalogFolder==g.Id;
        var content=Rail(rail ? 9:4,!rail);
        content.HorizontalAlignment=rail ? HorizontalAlignment.Left:HorizontalAlignment.Center;
        if(rail)
        {
            content.Margin=new Thickness(10,0,0,0);
            var icon=Tile(FolderTints[g.Tint].Main,7); icon.Width=30;icon.Height=26;
            icon.Child=Symbol(FolderIcons[g.Badge],14,0xFFFFFF);
            content.Children.Add(icon);
        }
        else content.Children.Add(FolderArt(g.Tint,g.Badge,members.FirstOrDefault()));
        var name=Copy(g.Name,rail ? 12.5:14,selected ? Blue:Text,600);
        name.MaxWidth=rail ? 80:188;
        name.HorizontalAlignment=HorizontalAlignment.Center;
        content.Children.Add(name);
        var count=Copy(rail ? $"{members.Length}" : UiF($"{members.Length} 个项目"),11.5,Sub);
        count.HorizontalAlignment=HorizontalAlignment.Center;content.Children.Add(count);
        var key=ActionKey(content,g.Name,()=>Visit(LibraryPage.Folder,g.Id),rail ? 0:202,rail ? 47:157,selected?Tint:null,10);
        if(rail)key.HorizontalContentAlignment=HorizontalAlignment.Left;
        key.RightTapped+=(_,e)=>
        {
            e.Handled=true;
            Menu(key,[(Ui("编辑文件夹"),()=>_=EditCatalogGroup(g)),(Ui("移除文件夹…"),()=>_=RemoveCatalogGroup(g))]);
        };
        key.AllowDrop=true;
        key.DragOver+=(_,e)=>
        {
            if(_dragProjects==null)return;
            e.AcceptedOperation=DataPackageOperation.Move;e.Handled=true;
            e.DragUIOverride.Caption=Ui("移到 ")+g.Name;
            key.Background=ColorOf(Tint);
        };
        key.DragLeave+=(_,_)=>key.Background=selected ? ColorOf(Tint) : ColorOf(Chrome,0);
        key.Drop+=(_,e)=>
        {
            if(_dragProjects is not { Length:>0 } keys)return;
            e.Handled=true; _dragProjects=null;
            ChangeCatalog(index=>index.File(keys,g.Id));
        };
        return key;
    }

    private async Task GetCover(ProjectEntry entry,Image target,int revision)
    {
        if(string.IsNullOrEmpty(entry.Poster))return;
        string key=entry.Poster;
        if(_posterImages.TryGetValue(key,out var image)){target.Source=image;return;}
        await _coverSlots.WaitAsync();
        try
        {
            if(_closed || revision!=_catalogRevision)return;
            if(_posterImages.TryGetValue(key,out image)){target.Source=image;return;}
            string path=AppStorage.RestorePath(key);
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\",StringComparison.Ordinal) ||
                !Formats.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase)) return;
            var file=await StorageFile.GetFileFromPathAsync(path);
            using var thumb=await file.GetThumbnailAsync(ThumbnailMode.VideosView,384,ThumbnailOptions.ResizeThumbnail);
            if(_closed || revision!=_catalogRevision || thumb?.Type!=ThumbnailType.Image)return;
            image=new BitmapImage { DecodePixelWidth=384 };
            await image.SetSourceAsync(thumb);
            if(_closed || revision!=_catalogRevision)return;
            if (_posterImages.Count>=40) _posterImages.Remove(_posterImages.Keys.First());
            _posterImages[key]=image;
            target.Source=image;
        }
        catch (Exception) { /* Missing media remains selectable for recovery. */ }
        finally { _coverSlots.Release(); }
    }

    private static FrameworkElement ProjectTrace(byte[] trace)
    {
        var band=Matrix(rows:[3,7,3,3]); band.RowSpacing=2;
        band.Height=22;
        if(trace.Length is <1 or >64)return band;
        for(int i=0;i<trace.Length;i++)band.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        for(int r=0;r<4;r++)
        {
            int Mask(int i)=>trace[i]&(r switch {0=>8,1=>3,2=>4|32,_=>16});
            for(int start=0;start<trace.Length;)
            {
                int v=Mask(start),end=start+1;
                while(end<trace.Length && Mask(end)==v)end++;
                if(v!=0)
                {
                    uint color=r switch {0=>0xC4C7CEu,1=>v==1 ? 0x4C79BBu:0x6894CEu,2=>0x9878C7u,_=>0x5CAE9Au};
                    var strip=Put(band,Tile(color,2),start,r);
                    strip.Margin=new Thickness(0,0,.5,0);
                    Grid.SetColumnSpan(strip,end-start);
                }
                start=end;
            }
        }
        return band;
    }

    private FrameworkElement ProjectTile(ProjectEntry entry,int revision)
    {
        string key=entry.Key;
        bool rows=_catalog.Rows;
        bool selected=_catalogSelection.Contains(key);
        var tile=rows ? Matrix([169,-1,0], [104]):Matrix([-1,0],[0,0]);
        tile.Background=selected ? ColorOf(Tint):ColorOf(Chrome,0);
        tile.CornerRadius=new CornerRadius(11);
        tile.Padding=new Thickness(4);
        var frame=Tile(0x242F48,10);
        frame.Height=rows ? 91:122;
        frame.BorderBrush=ColorOf(selected ? Blue:Sub,selected ? (byte)230:(byte)35);
        frame.BorderThickness=new Thickness(selected ? 2:1);
        var media=new Grid();
        frame.Child=media;
        media.Children.Add(Symbol("\uE8B9",27,0xB1C3DD));
        var picture=new Image {Stretch=Stretch.UniformToFill};
        media.Children.Add(picture);
        _=GetCover(entry,picture,revision);
        if (entry.Duration>0)
        {
            var time=Badge(Stamp(entry.Duration));
            time.VerticalAlignment=VerticalAlignment.Bottom;
            time.HorizontalAlignment=HorizontalAlignment.Right;
            time.Margin=new Thickness(7);media.Children.Add(time);
        }
        void ActivateProject()
        {
            if(KeyIsDown(WinKey.Control) || KeyIsDown(WinKey.Shift))
            {
                if(!_catalogSelection.Add(key))_catalogSelection.Remove(key);
                DrawCatalog();return;
            }
            OpenLibraryEntry(entry);
        }
        var cover=Put(tile,ActionKey(frame,Ui("打开 ")+entry.Title,ActivateProject,0,rows?91:122),0,0);
        cover.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        cover.Padding=new Thickness(0);
        if(!rows)
        {
            Grid.SetColumnSpan(cover,2);
            cover.SizeChanged+=(_,e)=>
            {
                double height=Math.Max(72,e.NewSize.Width*9/16);
                if(Math.Abs(height-cover.Height)>.5)cover.Height=frame.Height=height;
            };
        }
        string[] Selection()=>_catalogSelection.Contains(key) ? _catalogSelection.ToArray() : [key];
        cover.CanDrag=true;
        cover.DragStarting+=(_,e)=>
        {
            _dragProjects=Selection();
            e.AllowedOperations=DataPackageOperation.Move;
            e.Data.Properties.Title="BaiCut";
            e.Data.SetText("BaiCut");
        };
        cover.DropCompleted+=(_,_)=>_dragProjects=null;
        var words=Rail(rows ? 8:4,true);
        words.VerticalAlignment=VerticalAlignment.Center;
        words.Margin=rows ? new Thickness(20,0,18,0):new Thickness(1,7,0,0);
        var title=Copy(entry.Title,rows?15:13.5,Text,620);
        words.Children.Add(title);
        var date=new DateTime(entry.Modified,DateTimeKind.Utc).ToLocalTime();
        words.Children.Add(Copy(date.ToString("yyyy/MM/dd  HH:mm")+(entry.ClipCount>0 ? UiF($"    ·    {entry.ClipCount} 段"):Ui("    ·    空项目")),11.5,Sub));
        if(rows)words.Children.Add(ProjectTrace(entry.Trace));
        Put(tile,words,rows ? 1:0,rows ? 0:1);
        var actions=Put(tile,Rail(1),rows?2:1,rows?0:1);
        actions.VerticalAlignment=VerticalAlignment.Center;
        actions.Children.Add(ActionKey(Symbol(entry.Star ? "\uE735":"\uE734",14,entry.Star ? 0xDB991Du:Sub),
            entry.Star ? Ui("取消收藏"):Ui("收藏项目"),()=>ChangeCatalog(i=>i.Favorite([entry.Key],!entry.Star)),24,28));
        Button more=null!;
        more=Tool("\uE712",Ui("项目操作"),()=>Menu(more,CatalogActions(Selection())),14,25);
        actions.Children.Add(more);
        tile.RightTapped+=(_,e)=>{e.Handled=true;Menu(more,CatalogActions(Selection()));};
        return tile;
    }
}
