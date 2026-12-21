using NeuroBoneEditor.Features;
using Xunit;

namespace NeuroBoneEditor.Tests.Features;

public class SlowGameTests
{
    private static bool Run(SlowGame game, double fps, double seconds)
    {
        for (var ms = 0d; ms < seconds * 1000; ms += 1000 / fps)
            game.Next(1000 / fps);
        return game.IsSlow;
    }

    [Fact]
    public void TellsOnlyWhileTheGameStaysSlow()
    {
        var game = new SlowGame();
        Assert.False(Run(game, 100, 10));
        Assert.False(Run(game, 60, 10));
        Assert.True(Run(game, 30, 10));
        Assert.True(Run(game, 50, 10));
        Assert.False(Run(game, 60, 20));
        Assert.False(Run(game, 50, 10));
    }

    [Fact]
    public void OneBadMomentSaysNothing()
    {
        var game = new SlowGame();
        Run(game, 90, 5);
        Assert.False(game.Next(200));
        Assert.False(game.Next(60000));
        Assert.False(Run(game, 25, 1));
        Assert.False(Run(game, 90, 5));
    }
}
