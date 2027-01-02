using System.Text.Json;
using BaiCut.Core;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static string SceneFile => Path.Combine(ProjectHome, "scenes.json");
    private sealed record ScenePreset(string Name, CanvasLook Look);

    private static List<ScenePreset> UserScenes()
    {
        if (Program.Inspect != null || !File.Exists(SceneFile)) return [];
        if (new FileInfo(SceneFile).Length > 256 * 1024) throw new InvalidDataException(Ui("本机场景文件过大。"));
        return JsonSerializer.Deserialize<List<ScenePreset>>(File.ReadAllText(SceneFile), JsonSerializerOptions.Web) ?? [];
    }

    private void SceneControls(StackPanel panel, CanvasLook look)
    {
        var group = Matrix([-1, 6, 70]);
        Button presets = null!;
        presets = Put(group, Choice(Ui("场景预设"), Ui("切换背景、比例与窗口外观"), () =>
        {
            var scenes = new List<ScenePreset>
            {
                new(Ui("原始画面"),default), new(Ui("海风 · 教程"),new(1,9,1,3,58,true)),
                new(Ui("暮色 · 作品"),new(1,8,2,4,55)), new(Ui("松石 · 竖屏"),new(2,6,4,4,68)),
                new(Ui("薄雾 · 方形"),new(3,8,6,3,46))
            };
            try { scenes.AddRange(UserScenes()); }
            catch (Exception) { Notify(Ui("无法读取保存的场景，已显示内置预设。")); }
            Menu(presets, scenes.Select(x => (x.Name, (Action)(() =>
            {
                try { ChangeLook(x.Look); }
                catch (ArgumentException) { Notify(Ui("该预设数据无效。")); }
            }))));
        }, 0, height:32, fill: Tint));
        Put(group, Word(Ui("存预设"), Ui("仅保存画布样式到本机"), () => _ = SaveScene(look), 0, fill: Paper), 2);
        panel.Children.Add(group);
    }

    private async Task SaveScene(CanvasLook look)
    {
        if (_dialog || !Ready || Program.Inspect != null) return;
        _dialog = true;
        PausePlayback();
        string? tmp = null;
        try
        {
            var list = UserScenes();
            var field = new TextBox { Text = Ui("我的场景 ") + (list.Count + 1), Header = Ui("预设名称"), MaxLength = 24, MinWidth = 320 };
            var content = Rail(12, true);
            content.Children.Add(field);
            content.Children.Add(Copy(Ui("只保存画布样式，同名预设会更新。"), 12, Sub));
            var dialog = new ContentDialog
            {
                Title = Ui("保存场景预设"),
                XamlRoot = _root.XamlRoot,
                Content = content,
                PrimaryButtonText = Ui("保存"),
                CloseButtonText = Ui("取消"),
                DefaultButton = ContentDialogButton.Primary
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(field.Text)) return;
            var name = field.Text.Trim();
            list.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (list.Count >= 32) { Notify(Ui("最多保留 32 个预设，请使用已有名称更新。")); return; }
            list.Add(new(name, look));
            Directory.CreateDirectory(ProjectHome);
            tmp = Path.Combine(ProjectHome, $"scene-{Guid.NewGuid():N}.tmp");
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(list, JsonSerializerOptions.Web));
            File.Move(tmp, SceneFile, true);
            Notify(Ui("已存入本机场景预设。"));
        }
        catch (Exception ex) { Notify(Ui("保存失败。") + ex.Message); }
        finally
        {
            _dialog = false;
            if (tmp != null && File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }
}
