using System.IO.Compression;
using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Intelligence.Tests;

public sealed class ExchangeTests
{
    [Fact]
    public async Task ImportPackageHasRelativeUrlsAndEditableCutLocations()
    {
        var edit=new EditSession(Guid.NewGuid(),900000);
        edit.Split(180000);edit.Split(450000);
        var root=Directory.CreateTempSubdirectory("BaiCut-otio-");
        string movie=Path.Combine(root.FullName,"private.mp4"),package=Path.Combine(root.FullName,"sample.otioz");
        try
        {
            await File.WriteAllBytesAsync(movie,[1,2,3,4]);
            await StoryExchange.Bundle(edit.Current,"exam",new(1280,720),30,movie,package,default);
            using var zip=ZipFile.OpenRead(package);
            Assert.Equal(["content.otio","media/program.mp4"],zip.Entries.Select(entry=>entry.FullName));
            using var stream=zip.Entries[0].Open();
            using var doc=await JsonDocument.ParseAsync(stream);
            var clips=doc.RootElement.GetProperty("tracks").GetProperty("children")[0].GetProperty("children");
            Assert.Equal(3,clips.GetArrayLength());
            Assert.Equal(60,clips[1].GetProperty("source_range").GetProperty("start_time").GetProperty("value").GetDouble());
            Assert.Equal(90,clips[1].GetProperty("source_range").GetProperty("duration").GetProperty("value").GetDouble());
            Assert.DoesNotContain("private",doc.RootElement.GetRawText());
            Assert.Equal("media/program.mp4",clips[0].GetProperty("media_reference").GetProperty("target_url").GetString());
            Assert.Throws<ArgumentException>(()=>StoryExchange.Handoff("relative.otioz"));
            Assert.Equal("videocut",StoryExchange.Handoff(package).Scheme);
        }
        finally{File.Delete(movie);File.Delete(package);root.Delete();}
    }
}
