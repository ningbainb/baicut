using BaiCut.Core;
using System.Text.Json;

namespace BaiCut.Intelligence;

// Understand tool calls, never infer a user's intent from a list of words.
public sealed record ModelChoices(EditProposal Plan, bool UseTranscript, string? Translation)
{
    public static ModelChoices Read(string json, EditSnapshot state, IReadOnlyList<EditInstruction> candidates)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
        var root = doc.RootElement;
        string? target = null;
        bool transcript = false;
        var calls = root.GetProperty("edits");
        if (calls.GetArrayLength() > 512) throw new InvalidDataException("本轮返回的操作过多。");
        var selected = new List<EditInstruction>();
        var edits = new List<JsonElement>();
        foreach (var call in calls.EnumerateArray())
        {
            string op = call.GetProperty("op").GetString() ?? "";
            switch (op)
            {
                case "识别字幕": case "transcribe": transcript = true; break;
                case "生成双语字幕":
                case "translate":
                    target = call.GetProperty("text").GetString()?.Trim();
                    if (string.IsNullOrEmpty(target) || target.Length > 35 || target.Any(char.IsControl)) throw new InvalidDataException("没有收到有效的目标语言。");
                    transcript = true; break;
                case "删除片头准备": case "intro": selected.AddRange(candidates.Where(a => a.Kind == EvidenceKind.Intro)); break;
                case "删除片尾空白": case "outro": selected.AddRange(candidates.Where(a => a.Kind == EvidenceKind.Outro)); break;
                case "去除重复讲解": case "retakes": selected.AddRange(candidates.Where(a => a.Kind == EvidenceKind.Retake)); break;
                case "压缩中间停顿": case "pauses": selected.AddRange(candidates.Where(a => a.Kind == EvidenceKind.Pause)); break;
                case "去除语气词": case "fillers": selected.AddRange(candidates.Where(a => a.Kind == EvidenceKind.Filler)); break;
                case "采用单个剪点":
                case "candidate":
                    int id = call.GetProperty("n").GetInt32();
                    if (id <= 0 || id > candidates.Count || id > 50) throw new InvalidDataException("候选剪点编号超出范围。");
                    selected.Add(candidates[id - 1]);
                    break;
                case "改成竖屏":
                case "改成横屏":
                case "改成方形":
                case "恢复原比例":
                case "使用暮色场景":
                    edits.Add(JsonSerializer.SerializeToElement(new
                    {
                        op = "scene",
                        n = op switch
                        {
                            "改成竖屏" => 4,
                            "改成横屏" => 2,
                            "改成方形" => 5,
                            "使用暮色场景" => 3,
                            _ => 1
                        }
                    }));
                    break;
                default:
                    var fields = call.Deserialize<Dictionary<string, JsonElement>>()!;
                    fields["op"] = JsonSerializer.SerializeToElement(op switch
                    {
                        "剪掉区间" => "cut",
                        "删除指定句" => "remove",
                        "添加标题" => "title",
                        "添加字幕" => "add",
                        "修改字幕" => "caption",
                        "调整字幕字号" => "style",
                        "放大画面" => "zoom",
                        "设置音量" => "volume",
                        _ => op
                    });
                    edits.Add(JsonSerializer.SerializeToElement(fields)); break;
            }
        }
        var message = root.TryGetProperty("message", out var msg) ? msg.GetString() ?? "" : "";
        var items = EditProposal.Parse(AssistantLanguage.Serialize(new { message, edits }), state);
        transcript |= items.Changes.Any(x => x.Action is EditIntent.ChangeText or EditIntent.SubtitleStyle);
        return new(new(state, message, items.Changes.Concat(selected).Distinct()), transcript, target);
    }
}
