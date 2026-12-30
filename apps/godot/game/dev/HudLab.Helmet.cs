using Echolot.Core;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Dev;

/// <summary>
/// States with the helmet: a recorded picture of the ground, in front of it an approximation of game/shaders/post/visor.glsl, so that rim,
/// golden visor and mist can be judged together with the instruments.
/// </summary>
/// <remarks>
/// The approximation has the same shapes and tints, but no light from the scene, no scratches, no blur and no exposure: the real
/// pass works before the picture is brought to the screen. It says nothing about how bright the helmet is in the game.
/// </remarks>
public partial class HudLab
{
    private static string[] HelmetStates =>
    [
        "helmetbright", "helmetdark", "helmetblack", "helmetgold", "helmetgolddark", "helmetmist", "helmetlow", "helmetlowgold", "helmetleft", "helmetright",
        "helmetdown", "helmettalk", "helmetfight", "helmetcrew", "helmetcrewdown", "helmetfade",
    ];

    private const string Pane = """
        shader_type canvas_item;
        render_mode unshaded;
        uniform sampler2D uPhoto : filter_linear;
        uniform vec4 uLag;
        uniform float uGold;
        uniform float uAsp;
        uniform float uWide;
        vec3 linear(vec3 c) { return pow(c, vec3(2.2)); }
        void fragment() {
            vec2 n = vec2(UV.x - .5, .5 - UV.y) * 2. * vec2(uAsp, 1.), q = n + uLag.xy * vec2(-1., 1.) * 1.6, e = vec2(uAsp * 1.045 + .03, 1.12);
            vec2 k = abs((q - vec2(0., .045 + uLag.z)) / e);
            float d = pow(pow(k.x, 3.4) + pow(k.y, 3.4), 1. / 3.4) - 1.;
            vec3 c = linear(texture(uPhoto, vec2((UV.x - .5) * uAsp / uWide + .5, UV.y)).rgb);
            float low = smoothstep(.45, 1.2, -q.y + abs(q.x) * .12 / uAsp) * smoothstep(-.42, -.02, d + .04), fog = clamp(uLag.w * low, 0., .7);
            c = mix(c, c * .86 + .035, fog);
            float yE = mix(1.35, -1.5, uGold) + .10 * q.x * q.x / (uAsp * uAsp);
            c *= mix(vec3(1.), vec3(.36, .285, .165), step(.001, uGold) * smoothstep(-.012, .012, q.y - yE));
            c += .012 * exp(-abs(d + .085) * 70.) * smoothstep(-.9, .9, q.y * .4 + abs(q.x) / uAsp);
            float rim = smoothstep(-.016, .020, d), seal = 1. - smoothstep(.034, .052, d);
            c = mix(c, mix(vec3(.30, .295, .28), vec3(.030, .031, .034), seal) * .10 * exp(-max(0., d - .05) * 5.5), rim);
            COLOR = vec4(pow(c, vec3(1. / 2.2)), 1.);
        }
        """;

    private void Helmeted(string photo)
    {
        var eva = g.Get<Eva>("eva")!;
        var image = photo.Length > 0 ? Image.LoadFromFile(Goldens($"shots/{photo}.webp")) : Image.CreateEmpty(16, 9, false, Image.Format.Rgb8);
        var size = _back.GetViewportRect().Size;
        var pane = new ShaderMaterial { Shader = new Shader { Code = Pane } };
        pane.SetShaderParameter("uPhoto", ImageTexture.CreateFromImage(image));
        pane.SetShaderParameter("uLag", new Vector4((float)eva.HeadLagX, (float)eva.HeadLagY, (float)HelmetPane.Down(eva.Pitch), (float)eva.VisorFog));
        pane.SetShaderParameter("uGold", eva.VisorGold);
        pane.SetShaderParameter("uAsp", size.X / size.Y);
        pane.SetShaderParameter("uWide", (float)image.GetWidth() / image.GetHeight());
        _back.AddChild(new ColorRect { Size = size, Material = pane, MouseFilter = Control.MouseFilterEnum.Ignore });
    }

    private Action<double>? _fog, _gold;

    /// <summary>Mist on the pane and position of the golden visor, without allocating anything.</summary>
    internal void Breathe(double fog, double gold)
    {
        var eva = g.Get<Eva>("eva")!;
        _fog ??= Setter(nameof(Eva.VisorFog));
        _gold ??= Setter(nameof(Eva.VisorGold));
        _fog(fog);
        _gold(gold);

        // Only valid for the game of the present state.
        Action<double> Setter(string name) => typeof(Eva).GetProperty(name)!.SetMethod!.CreateDelegate<Action<double>>(eva);
    }

    private void HelmetState(string state)
    {
        (_fog, _gold) = (null, null);
        Walking();
        var eva = g.Get<Eva>("eva")!;
        void Visor(double fog, bool down)
        {
            Give(eva, nameof(Eva.VisorFog), fog);
            Give(eva, nameof(Eva.VisorGold), down ? 1.0 : 0.0);
            eva.Visor = down;
        }
        Visor(state.Contains("mist", StringComparison.Ordinal) ? 0.95 : 0.08, state.Contains("gold", StringComparison.Ordinal));
        if (state.Contains("low", StringComparison.Ordinal)) eva.O2 = 0.17;
        var goal = Loc.L("Geh zum Empfängerschrank", "Walk to the receiver cabinet");
        switch (state)
        {
            case "helmetleft":
                (eva.HeadLagX, eva.HeadLagY) = (-0.16, -0.12);
                break;
            case "helmetright":
                (eva.HeadLagX, eva.HeadLagY) = (0.16, 0.12);
                break;
            case "helmetdown":
                eva.Pitch = -1.35;
                break;
            case "helmetfade":
                // The game fades to black; the interface goes with it, a little later.
                g.Pipeline.Fade = 0.35;
                break;
            case "helmettalk":
                Ui.Prompt("interact", Loc.L("Klappe öffnen", "Open the hatch"), new PromptOpts("F", 0.45));
                Ui.Subtitle("lot", Loc.L("Ohne Anzug würdest du hier keine tausend Gramm wiegen. Ein beherzter Schritt, und du bist minutenlang unterwegs. Bleib tief, bleib langsam.",
                    "Without the suit you would weigh less than a kilogram here. One bold step and you are off the ground for minutes. Stay low, stay slow."), 9);
                break;
            case "helmetfight":
                Fighting();
                break;
        }
        if (state.StartsWith("helmetcrew", StringComparison.Ordinal))
        {
            Frames(10);
            var hud = (CrewHud)Crew.Ui;
            hud.Role(Loc.L("Du trägst den Empfänger", "You carry the receiver"), Loc.L("Friedrich-Wilhelm hält das Kabel.", "Friedrich-Wilhelm holds the cable."));
            hud.Tasks(
            [
                new CrewTask("a", Loc.L("Empfängerschrank öffnen", "Open the receiver cabinet"), true),
                new CrewTask("b", Loc.L("Netz der Antenne spannen", "Stretch the net of the antenna"), false),
                new CrewTask("c", Loc.L("Kabel vom Schiff holen", "Fetch the cable from the ship"), false),
            ]);
            Ui.Notify(Loc.L("Ada ist an Bord", "Ada is aboard"));
            Ui.Notify(Loc.L("Logbuch: Station Daedalus", "Logbook: Daedalus station"), "log");
            Ui.Subtitle("falk", Loc.L("Kurz die Lage. Seit elf Tagen hört unser Teleskop auf der Mondrückseite etwas.", "Here is where we stand. For eleven days our telescope has been hearing something."), 9);
            Crew.Pings.Phrase(1);
            if (state == "helmetcrewdown")
            {
                // The journey of this crew has not begun, so nobody sends where they are. Without somebody near one does not lie there and wait.
                Give(Crew.Members[1], nameof(Member.Body), new CrewBody { Pos = eva.Pos + new DVec3(-6, 5, 0) });
                eva.O2 = 0;
                if (!Crew.Help.Fall()) GD.PushError("not lying on the ground");
            }
            Frames(30);
        }
        Ui.Objective(goal, state == "helmettalk" ? Loc.L("Er steht hinter dem Mast.", "It stands behind the mast.") : null);
        Helmeted(state switch { "helmetblack" => "", "helmetdark" or "helmetgolddark" => "triton_ground", _ => "moon_2m_low_sun" });
    }
}
