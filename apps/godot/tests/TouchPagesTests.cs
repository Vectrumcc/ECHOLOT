using Echolot.Core;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>Settings and the page about the controls on a touchscreen.</summary>
public class TouchPagesTests
{
    private static SettingGroup Last(Settings s, bool touch, Action? changed = null) => SettingsPage.Groups(s, changed ?? (() => { }), touch)[^1];

    [Fact]
    public void FingersHaveTheirOwnSettings()
    {
        var changes = 0;
        var s = new Settings();
        var rows = Last(s, true, () => changes++).Rows;
        Assert.Equal(["Größe der Knöpfe", "Deutlichkeit", "Empfindlichkeit", "Blick hoch/runter", "Stick", "Vibration", "Erste Schritte", "Alle Hinweise"], rows.Select(r => r.Label));
        ((RangeRow)rows[0]).Put(9);
        ((RangeRow)rows[1]).Put(0);
        ((RangeRow)rows[2]).Put(2);
        ((ChoiceRow)rows[3]).Set(1);
        ((ChoiceRow)rows[4]).Set(1);
        ((ChoiceRow)rows[5]).Set(1);
        ((ChoiceRow)rows[6]).Set(1);
        Assert.Equal((Settings.LargestTouch, 0.2, 2.0, true, true, false, false), (s.TouchSize, s.TouchStrength, s.TouchSensitivity, s.InvertY, s.LeftHanded, s.Vibration, s.FirstSteps));
        Assert.Equal(7, changes);
        Assert.Equal(1, s.Sensitivity);
    }

    [Fact]
    public void WithoutATouchscreenNothingChanges()
    {
        Assert.Equal(["Mausempfindlichkeit", "Mausachse hoch/runter"], Last(new Settings(), false).Rows.Select(r => r.Label));
    }

    [Fact]
    public void AskingForTheFirstStepsShowsThemAgain()
    {
        var s = new Settings();
        s.TouchLearned.Add("aim");
        var stored = 0;
        var rows = SettingsPage.Groups(s, () => stored++, true)[^1].Rows;
        // Switching them off and on again only goes on where they were.
        var row = (ChoiceRow)rows[^2];
        row.Set(1);
        row.Set(0);
        Assert.True(s.FirstSteps);
        Assert.Single(s.TouchLearned);
        var again = (ActionRow)rows[^1];
        Assert.True(again.May());
        again.Go();
        Assert.Empty(s.TouchLearned);
        Assert.Equal(3, stored);
        Assert.False(again.May(), "there is nothing left to show again");
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    public void ThePageShowsSymbols(bool left, bool crew, bool pad)
    {
        var groups = TouchPage.Groups(left, crew, pad);
        Assert.Equal(4 + (crew ? 1 : 0) + (pad ? 1 : 0) + (crew && pad ? 1 : 0), groups.Count);
        Assert.Equal(crew, groups[0].Title == "Mannschaft");
        var stick = groups.SelectMany(g => g.Rows).First(r => r.Labels()[0] == TouchText.Sign("stick"));
        Assert.StartsWith(left ? "Mit dem rechten Daumen schieben: " : "Mit dem linken Daumen schieben: ", stick.What);
        foreach (var row in groups.Take(4).SelectMany(g => g.Rows)) Assert.All(row.Labels(), name => Assert.Equal(TouchText.Open, name[0]));
    }
}
