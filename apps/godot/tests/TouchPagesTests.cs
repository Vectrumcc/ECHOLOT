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
        Assert.Equal(["Größe der Knöpfe", "Deutlichkeit", "Empfindlichkeit", "Blick hoch/runter", "Stick", "Vibration", "Erste Schritte"], rows.Select(r => r.Label));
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
        var row = (ChoiceRow)Last(s, true).Rows[^1];
        row.Set(1);
        Assert.Single(s.TouchLearned);
        row.Set(0);
        Assert.True(s.FirstSteps);
        Assert.Empty(s.TouchLearned);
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
        Assert.StartsWith(left ? "Daumen rechts: " : "Daumen links: ", stick.What);
        foreach (var row in groups.Take(4).SelectMany(g => g.Rows)) Assert.All(row.Labels(), name => Assert.Equal(TouchText.Open, name[0]));
    }
}
