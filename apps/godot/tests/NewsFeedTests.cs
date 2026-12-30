using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>How the news of the interface get to the displays of the cockpit, and which of them is drawn next.</summary>
[Collection("Language")]
public class NewsFeedTests
{
    private const double Dt = 1 / 60.0;

    private readonly GameCore _g = new(new MemoryStorage(), 1);
    private readonly CockpitPages _pages = new(new ListeningCanvas());
    private readonly DisplayTurns _turns = CockpitPages.Turns();
    private readonly UiState _state;
    private readonly CabinNews _news;
    private readonly HudPlaces _places;
    private readonly NewsFeed _feed;

    public NewsFeedTests()
    {
        _g.Add(new Flight(_g)).Cam = "cockpit";
        _g.SetMode("flight");
        var sources = new HudSources { Power = () => 1 };
        _state = new UiState(_g);
        _places = new HudPlaces(_g, sources);
        _news = new CabinNews(_g, _state, new Readouts(_g, sources), new IceReadout(_g), _places);
        _feed = new NewsFeed(_pages, _turns);
        Next();
        _feed.Follow(_news);
        while (_turns.Take() >= 0) { }
    }

    private void Next()
    {
        _places.Update(1280, 720, 1, false, false);
        _news.Update(Dt, true, false);
        _turns.Step(Dt);
    }

    [Fact]
    public void WithIntegratedDisplays_ThePagesHaveTheNews_AndClassicOnesHaveNot()
    {
        Assert.Same(_news, _pages.News);
        Assert.Same(_news, _feed.Shown);
        Assert.False(_turns.Urgent);
        _g.Settings.Displays = "classic";
        Next();
        _feed.Follow(_news);
        Assert.Null(_pages.News);
        Assert.Null(_feed.Shown);
        // All pages are others now.
        Assert.Equal(CockpitPages.Count, Enumerable.Range(0, 20).Select(_ => _turns.Take()).Where(i => i >= 0).Distinct().Count());
        _g.Settings.Displays = "integrated";
        Next();
        _feed.Follow(_news);
        Assert.Same(_news, _pages.News);
        Assert.True(_turns.Urgent);
        _feed.Follow(null);
        Assert.Null(_pages.News);
    }

    [Fact]
    public void WhatHasChanged_IsDrawnNext_AndNothingElse()
    {
        _feed.Follow(_news);
        Assert.Equal(-1, _turns.Take());
        _state.Objective("Fliege zum Mond", "");
        Next();
        _feed.Follow(_news);
        Assert.Equal(4, _turns.Take());
        _feed.Follow(_news);
        Assert.Equal(-1, _turns.Take());
    }

    [Fact]
    public void Follow_AllocatesNothing()
    {
        _feed.Follow(_news);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) _feed.Follow(_news);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
