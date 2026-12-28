namespace Echolot.Core.Ui;

/// <summary>The page about the controls on a touchscreen: the symbols of the buttons and what they do. The other one, with keys, is <see cref="Controls"/>.</summary>
public static class TouchPage
{
    /// <param name="gamepad">One is plugged in: its buttons stand at the end.</param>
    public static IReadOnlyList<ControlGroup> Groups(bool leftHanded, bool crew, bool gamepad)
    {
        List<ControlGroup> groups = [Everywhere(crew), Ship(leftHanded), OnFoot(leftHanded), Capsule(leftHanded)];
        if (crew) groups.Insert(0, Crew());
        if (gamepad) groups.Add(new ControlGroup(new LText("Gamepad", "Gamepad"), Controls.Pad));
        if (gamepad && crew) groups.Add(Controls.CrewPad);
        return groups;
    }

    private static ControlRow Row(string sign, string de, string en) => new([ControlKey.Sign(sign)], new LText(de, en));
    private static ControlRow Row(string one, string other, string de, string en) => new([ControlKey.Sign(one), ControlKey.Sign(other)], new LText(de, en));

    private static ControlRow Stick(bool leftHanded, string de, string en) =>
        leftHanded ? Row("stick", "Mit dem rechten Daumen schieben: " + de, "Push with your right thumb: " + en) : Row("stick", "Mit dem linken Daumen schieben: " + de, "Push with your left thumb: " + en);

    private static ControlRow View(bool leftHanded, string de, string en) =>
        leftHanded ? Row("look", "Mit dem linken Daumen ziehen: " + de, "Drag with your left thumb: " + en) : Row("look", "Mit dem rechten Daumen ziehen: " + de, "Drag with your right thumb: " + en);

    private static ControlGroup Everywhere(bool crew) => new(new LText("Überall", "Everywhere"),
    [
        Row("scan", "Halten: anpeilen und erfassen", "Hold: aim and scan"),
        // A crew agrees on every line.
        crew ? Row("skip", "Untertitel antippen: weiter", "Tap the subtitle: next") : Row("skip", "Untertitel antippen: weiter. Halten: ganzes Gespräch überspringen", "Tap the subtitle: next. Hold: skip the whole conversation"),
        Row("more", "Alles Übrige: Karte, Logbuch, Foto, Ansicht, Licht und Horcher", "Everything else: map, logbook, photo, view, lights and Listener"),
        Row("cruise", "Automatik zum Ziel: Schiff, Kapsel und zu Fuß", "Autopilot to destination: ship, capsule and on foot"),
        Row("nearer", "farther", "Zwei Finger, von außen: Kamera näher oder weiter weg", "Two fingers, from outside: camera closer or farther away"),
        Row("pause", "Pause", "Pause"),
    ]);

    private static ControlGroup Ship(bool leftHanded) => new(new LText("Im Schiff", "In the ship"),
    [
        Stick(leftHanded, "Schub voraus und zurück, seitlich versetzen", "thrust forward and back, move sideways"),
        Row("lock", "Weit nach vorn schieben und loslassen: Der Schub bleibt. Kurz antippen: Er endet", "Push far ahead and let go: the thrust stays. Tap briefly: it ends"),
        View(leftHanded, "Nase ausrichten. Je weiter, desto schneller", "point the nose. The farther, the faster"),
        Row("up", "down", "Steigen und sinken, abheben", "Climb and descend, lift off"),
        Row("boost", "Voller Schub", "Full thrust"),
        Row("brake", "Bis zum Stillstand bremsen", "Brake to a standstill"),
        Row("gear", "Fahrwerk", "Landing gear"),
        Row("autoland", "Landeautomatik", "Autoland"),
        Row("rollLeft", "rollRight", "Rollen", "Roll"),
        Row("horizon", "Zum Horizont ausrichten", "Level with the horizon"),
        Row("decouple", "Antriebsregelung lösen, frei treiben", "Decouple drive control, drift freely"),
        Row("look", "Umsehen, ohne das Schiff zu drehen", "Look around without turning the ship"),
    ]);

    private static ControlGroup OnFoot(bool leftHanded) => new(new LText("Zu Fuß", "On foot"),
    [
        Stick(leftHanded, "gehen", "walk"),
        Row("run", "Den Stick ganz nach außen: laufen", "The stick all the way out: run"),
        View(leftHanded, "umsehen", "look around"),
        Row("jump", "Springen", "Jump"),
        Row("lights", "Helmlampe", "Helmet lamp"),
        Row("visor", "Sonnenvisier", "Sun visor"),
        Row("view", "Eigene Sicht oder Blick von außen", "First person or outside view"),
    ]);

    private static ControlGroup Capsule(bool leftHanded) => new(new LText("In der Tauchkapsel", "In the diving capsule"),
    [
        Stick(leftHanded, "vor und zurück, seitlich versetzen", "forward and back, move sideways"),
        View(leftHanded, "ausrichten", "aim"),
        Row("up", "down", "Auftauchen und abtauchen", "Rise and dive"),
        Row("brake", "Anhalten", "Stop"),
        Row("ping", "Sonar-Ping", "Sonar ping"),
    ]);

    private static ControlGroup Crew() => new(new LText("Mannschaft", "Crew"),
    [
        Row("seat1", "Ans Steuer, oder das Steuer behalten", "Take the controls, or keep them"),
        new([ControlKey.Sign("seat2"), ControlKey.Sign("seat3"), ControlKey.Sign("seat4")], new LText("Durch einen Sensorkopf schauen, eine Kamera auf dem Rumpf: Mast, Bauch, Heck", "Look through a sensor head, a camera on the hull: mast, belly, stern")),
        Row("nearer", "farther", "Am Kopf: näher heran, weiter weg", "At a head: closer, wider"),
        Row("power", "Am Kopf halten: Kraft geben", "Hold at a head: give power"),
        Row("view", "Vom Kopf zurück in die Kabine", "Back from the head to the cabin"),
        Row("mark", "Marke setzen, wohin du schaust", "Set a mark where you are looking"),
        Row("phrase", "Den anderen etwas zurufen", "Call something to the others"),
        Row("group", "Zu den anderen aufschließen", "Catch up with the others"),
    ]);

    public static LText Footer { get; } = new("Was du gerade tun kannst, steht als Knopf mit Worten im Bild. Alles andere liegt hinter den drei Punkten.",
        "Whatever you can do right now is a button with words in the picture. Everything else is behind the three dots.");
}
