using Tweaker.Apply;
using Xunit;

namespace Tweaker.Tests;

public sealed class SecurityTests : IDisposable
{
    private readonly string _dir = Path.GetFullPath(Directory.CreateTempSubdirectory("potu-sec-").FullName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Make(string name, string text = "x")
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Hash(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Helper_will_not_read_or_delete_a_file_that_is_not_a_request()
    {
        var victim = Make("important.dll", "content");
        Assert.Throws<InvalidDataException>(() => ProcessElevator.TakeRequestFile($"@{victim}|{Hash("content")}"));
        Assert.True(File.Exists(victim));
    }

    [Fact]
    public void Helper_takes_its_own_request_file_and_removes_it()
    {
        var file = Make($"potu-request-{Guid.NewGuid():N}.txt", "payload");
        Assert.Equal("payload", ProcessElevator.TakeRequestFile($"@{file}|{Hash("payload")}"));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Delete_removes_a_read_only_file_where_it_really_is()
    {
        var file = Make("a.tmp");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        Assert.True(ExactDelete.TryDelete(file));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Delete_refuses_to_go_through_a_junction()
    {
        var real = Make(Path.Combine("elsewhere", "keep.txt"));
        var link = Path.Combine(_dir, "temp");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(real)}\"")
            { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        Assert.True(File.Exists(Path.Combine(link, "keep.txt")));

        Assert.False(ExactDelete.TryDelete(Path.Combine(link, "keep.txt")));
        Assert.True(File.Exists(real));
        Directory.Delete(link); // the junction only
    }
}
