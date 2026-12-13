using System.Reflection;
using Tweaker.Apply;
using Xunit;

namespace Tweaker.Tests;

public class ReadCacheTests
{
    [Fact]
    public void Clearing_every_cache_makes_the_next_read_load_again()
    {
        var type = typeof(ProcessElevator).Assembly.GetType("Tweaker.Apply.ReadCache", true)!;
        var value = "old";
        Func<Dictionary<string, string>> load = () => new() { ["k"] = value };
        var cache = Activator.CreateInstance(type, load)!;
        string? Get() => (string?)type.GetMethod("Get")!.Invoke(cache, ["k"]);

        Assert.Equal("old", Get());
        value = "new";
        Assert.Equal("old", Get()); // still cached, as after an elevated write in another process
        type.GetMethod("ClearAll", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
        Assert.Equal("new", Get());
    }
}
