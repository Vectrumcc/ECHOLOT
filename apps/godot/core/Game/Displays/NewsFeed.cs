using Echolot.Core.Ui;

namespace Echolot.Core.Game;

/// <summary>Hands the news of the interface to the pages of the cockpit, and lets a display with something new be drawn next.</summary>
public sealed class NewsFeed(CockpitPages pages, DisplayTurns turns)
{
    private readonly int[] _versions = new int[CockpitPages.Count];

    /// <summary>What the pages show now; null = they are those of the browser version.</summary>
    public CabinNews? Shown => pages.News;

    /// <summary>Once per frame, before the displays are drawn.</summary>
    /// <param name="news">Null = there is no interface.</param>
    public void Follow(CabinNews? news)
    {
        if (news is { Integrated: false }) news = null;
        if (pages.News != news)
        {
            pages.News = news;
            turns.Refresh();
        }
        for (var i = 0; news is not null && i < _versions.Length; i++)
        {
            if (news.Version(i) == _versions[i]) continue;
            _versions[i] = news.Version(i);
            turns.Hurry(i);
        }
    }
}
