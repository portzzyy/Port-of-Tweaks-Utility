using System.Text;
using Tweaker.Apply;
using Xunit;

namespace Tweaker.Tests;

public class ElevationTests
{
    [Fact]
    public void Helper_passes_its_reason_back_to_the_app()
    {
        // An unknown id is refused before anything is written.
        var id = Guid.NewGuid();
        var json = $"{{\"TweakId\":\"no.such.tweak\",\"TargetId\":\"\",\"Exists\":false,\"Value\":null,\"ErrorId\":\"{id}\"}}";
        var file = Path.Combine(Path.GetTempPath(), $"potu-error-{id:N}.txt");
        try
        {
            Assert.Equal(2, ProcessElevator.RunElevatedWrite(Convert.ToBase64String(Encoding.UTF8.GetBytes(json)), _ => { }));
            Assert.Contains("no.such.tweak", File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }
}
