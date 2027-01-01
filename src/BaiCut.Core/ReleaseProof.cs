using System.Security.Cryptography;
using System.Text.Json;

namespace BaiCut.Core;

public sealed partial record BaiCutRelease
{
    private static (string Notes, string Proof) SplitNotes(string body)
    {
        const string marker="<!-- baicut-v1 ";
        int start=body.IndexOf(marker,StringComparison.Ordinal);
        var proof="";
        if(start>=0)
        {
            int end=body.IndexOf(" -->",start,StringComparison.Ordinal);
            if(end>start && end-start<4096) proof=body[(start+marker.Length)..end];
            body=body[..start];
        }
        // Plain text only. No links, downloaded thumbnails or embedded HTML.
        var notes=body[..Math.Min(12000,body.Length)].Split('\n')
            .Select(t=>t.Trim().TrimStart('-','*','#',' ').Replace("**","").Replace("`",""))
            .Where(t=>t.Length is >0 and <=180 && !t.Contains("http",StringComparison.OrdinalIgnoreCase)
                && t.IndexOfAny(['<','>','|','[',']'])<0 && !t.StartsWith("SHA",StringComparison.OrdinalIgnoreCase))
            .Take(7);
        return (string.Join("\n",notes),proof);
    }

    public long Verify(byte[] publicKey,long unixTime,long floor)
    {
        try
        {
            var pieces=Proof.Split('.');
            if(pieces.Length!=2)throw new InvalidDataException("更新没有签名清单。");
            var bytes=Convert.FromBase64String(pieces[0]);
            var signature=Convert.FromBase64String(pieces[1]);
            using var verifier=ECDsa.Create();
            verifier.ImportSubjectPublicKeyInfo(publicKey,out int read);
            if(read!=publicKey.Length||verifier.KeySize!=256||
                !verifier.VerifyData(bytes,signature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new InvalidDataException("无法验证更新清单。");
            using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=3});
            var r=doc.RootElement;
            long number=r.GetProperty("sequence").GetInt64();
            var field=Portable?"portable":"setup";
            if(number<1||number<floor||r.GetProperty("version").GetString()!=Version||
                r.GetProperty("expires").GetInt64()<=unixTime||r.GetProperty("revoked").GetBoolean()||
                r.GetProperty(field+"Bytes").GetInt64()!=Size||r.GetProperty(field).GetString()!=Sha256)
                throw new InvalidDataException("更新已撤回、过期或文件不一致。");
            return number;
        }
        catch(Exception ex) when(ex is CryptographicException or ArgumentException or FormatException
            or JsonException or InvalidOperationException or KeyNotFoundException)
        {throw new InvalidDataException("更新清单无效。",ex);}
    }

    public bool SameArtifact(BaiCutRelease? next) =>
        next!=null && Version==next.Version && Portable==next.Portable && Sha256==next.Sha256 && Size==next.Size;
}
