using System.Text.RegularExpressions;

namespace Echolot.Tests;

/// <summary>What the files of the project say about the Android app. scripts/android.sh asks the finished app the same.</summary>
public class AndroidPresetTests
{
    private static readonly string Game = Path.Combine(Folder(), "game");
    private static readonly string Presets = File.ReadAllText(Path.Combine(Game, "export_presets.cfg"));
    private static readonly string Project = File.ReadAllText(Path.Combine(Game, "project.godot"));

    private static string Folder([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetDirectoryName(Path.GetDirectoryName(here))!;

    /// <summary>The lines of a preset with its options, by the name of the preset.</summary>
    private static Dictionary<string, string> Preset(string name)
    {
        var number = Regex.Match(Presets, $"""\[preset\.(\d+)\]\s+name="{name}"\s""").Groups[1].Value;
        Assert.True(number.Length > 0, $"no preset {name}");
        return Values(Presets, $"preset.{number}").Concat(Values(Presets, $"preset.{number}.options")).ToDictionary();
    }

    private static Dictionary<string, string> Values(string file, string section)
    {
        var part = Regex.Match(file, $@"^\[{Regex.Escape(section)}\]$(.*?)(?=^\[|\z)", RegexOptions.Multiline | RegexOptions.Singleline).Groups[1].Value;
        return part.Split('\n').Where(line => line.Contains('=') && line[0] != ';').Select(line => line.Split('=', 2)).ToDictionary(x => x[0], x => x[1].Trim('"'));
    }

    [Fact]
    public void OneAppForArm64WithTheFilesOfTheOtherBuilds()
    {
        var (android, linux) = (Preset("Android"), Preset("Linux"));
        Assert.Equal("io.github.johannso.echolot", android["package/unique_name"]);
        Assert.Equal("ECHOLOT", android["package/name"]);
        Assert.Equal(Core.Build.Version, android["version/name"]);
        Assert.Equal("false", android["gradle_build/use_gradle_build"]);
        Assert.Equal("arm64-v8a", string.Join(",", android.Where(x => x.Key.StartsWith("architectures/") && x.Value == "true").Select(x => x.Key[14..])));
        foreach (var key in (string[])["export_filter", "include_filter", "exclude_filter"]) Assert.Equal(linux[key], android[key]);
    }

    [Fact]
    public void OnlyInternetAndVibration()
    {
        var android = Preset("Android");
        Assert.Equal("internet,vibrate", string.Join(",", android.Where(x => x.Key.StartsWith("permissions/") && x.Value == "true").Select(x => x.Key[12..]).Order()));
        Assert.Equal("PackedStringArray()", android["permissions/custom_permissions"]);
    }

    /// <summary>The repository is public.</summary>
    [Fact]
    public void NoKeyInThePreset() => Assert.All(Preset("Android").Where(x => x.Key.StartsWith("keystore/")), x => Assert.Equal("", x.Value));

    [Fact]
    public void IconsAreThereAndStayOutOfThePack()
    {
        var icons = Preset("Android").Where(x => x.Key.StartsWith("launcher_icons/")).ToList();
        Assert.Equal(4, icons.Count);
        Assert.All(icons, x => Assert.True(File.Exists(Path.Combine(Game, x.Value.Replace("res://", ""))), x.Key));
        Assert.True(File.Exists(Path.Combine(Game, "icons", ".gdignore")));
    }

    /// <summary>Without it the app needs more memory than a phone has: import/phone/plugin.gd.</summary>
    [Fact]
    public void PicturesArePackedForPhones()
    {
        Assert.Contains("res://import/phone/plugin.cfg", Values(Project, "editor_plugins")["enabled"]);
        Assert.True(File.Exists(Path.Combine(Game, "import", "phone", "plugin.cfg")));
        Assert.Contains("import/*", Preset("Android")["exclude_filter"]);
    }

    [Fact]
    public void LandscapeBothWaysAndNoEndByTheBackGesture()
    {
        var display = Values(Project, "display");
        Assert.Equal("4", display["window/handheld/orientation"]); // by the sensor, landscape only
        Assert.Equal("false", display["window/size/resizable.android"]);
        Assert.Equal("true", display["window/energy_saving/keep_screen_on"]);
        Assert.Equal("false", Values(Project, "application")["config/quit_on_go_back"]);
        Assert.Equal("true", Values(Project, "rendering")["textures/vram_compression/import_etc2_astc"]);
        Assert.Equal("true", Preset("Android")["screen/immersive_mode"]);
    }
}
