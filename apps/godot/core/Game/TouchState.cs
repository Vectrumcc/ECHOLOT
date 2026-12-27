namespace Echolot.Core.Game;

/// <summary>
/// The touchscreen as a device beside keys and gamepad. Whoever draws the controls (Ui/Touch) reports here what the fingers do;
/// <see cref="GameInput"/> asks it together with the other devices, so menus, mutes and lost focus count for it as well.
/// </summary>
/// <remarks>Report changes, not states: after <see cref="GameInput.ReleaseAll"/> nothing is held until a finger does something new.</remarks>
public sealed class TouchState
{
    /// <summary>From here on an analogue control counts as pressed, like the triggers of a gamepad.</summary>
    private const double PressedFrom = 0.3;
    /// <summary>Rad per second at full deflection: that of the right stick of a gamepad.</summary>
    private const double TurnX = 1100 * 0.0021, TurnY = 900 * 0.0021;

    private readonly GameInput _input;
    // Every action has its place from the start, so that nothing is allocated during play.
    private readonly Dictionary<string, double> _held = [];
    private readonly HashSet<string> _pressed = new(GameInput.Bindings.Count);
    private double _moveX, _moveY, _rateX, _rateY;
    private bool _freeLook, _touched;
    /// <summary>One bit for every finger, by its number.</summary>
    private uint _fingers;

    internal TouchState(GameInput input)
    {
        _input = input;
        foreach (var action in GameInput.Bindings.Keys) _held[action] = 0;
    }

    /// <summary>Factor for everything that turns the view. The mouse has one of its own.</summary>
    public double Sensitivity { get; set; } = 1;

    /// <summary>Counts up whenever everything was let go: fingers that still lie on the glass then belong to nothing any more.</summary>
    public int Releases { get; private set; }

    /// <summary>Fingers on the glass, on controls or beside them.</summary>
    public int Fingers => System.Numerics.BitOperations.PopCount(_fingers);

    // ---------- What the fingers do ----------

    /// <summary>A finger has come down anywhere.</summary>
    /// <param name="finger">Its number; the system keeps it until the finger is lifted.</param>
    public void FingerDown(int finger = 0)
    {
        _fingers |= 1u << finger;
        _touched = true;
        _input.TouchUsed();
    }

    public void FingerUp(int finger = 0) => _fingers &= ~(1u << finger);

    /// <summary>
    /// How far an action is held, 0…1. The way from below a third to above it is a press. Behind an open menu nothing begins: otherwise a finger
    /// that still lies there would steer as soon as the menu closes.
    /// </summary>
    public void Hold(string action, double value)
    {
        if (!_input.Enabled) value = 0;
        var before = _held[action]; // an unknown action is a mistake
        _held[action] = Math.Clamp(value, 0, 1);
        if (before <= PressedFrom && value > PressedFrom) _pressed.Add(action);
    }

    /// <summary>A press without holding.</summary>
    public void Tap(string action)
    {
        if (!_held.ContainsKey(action)) throw new ArgumentException("unknown action " + action);
        _pressed.Add(action);
    }

    /// <summary>The view follows a finger, rad.</summary>
    public void Move(double x, double y)
    {
        if (!_input.Enabled) return;
        _moveX += x * Sensitivity;
        _moveY += y * Sensitivity;
    }

    /// <summary>The view goes on turning while a finger rests away from where it came down, −1…1 like the right stick of a gamepad.</summary>
    public void Turn(double x, double y)
    {
        _rateX = _input.Enabled ? Math.Clamp(x, -1, 1) : 0;
        _rateY = _input.Enabled ? Math.Clamp(y, -1, 1) : 0;
    }

    /// <summary>Steps of the mouse wheel; parts of a step are fine.</summary>
    public void Zoom(double steps)
    {
        if (_input.Enabled) _input.Wheel += steps;
    }

    /// <summary>The view moves freely, the ship does not turn: the right mouse button.</summary>
    public bool FreeLook
    {
        get => _freeLook && _input.Enabled;
        set => _freeLook = value && _input.Enabled;
    }

    // ---------- For GameInput ----------

    internal double Held(string action) => _held.GetValueOrDefault(action);
    internal bool Pressed(string action) => _pressed.Contains(action);
    internal bool AnyPress => _touched || _pressed.Count > 0;
    internal (double X, double Y) View => (_moveX, _moveY);

    internal bool Active
    {
        get
        {
            if (_fingers != 0 || _touched || _pressed.Count > 0 || _moveX != 0 || _moveY != 0 || _rateX != 0 || _rateY != 0) return true;
            foreach (var value in _held.Values) if (value != 0) return true;
            return false;
        }
    }

    internal void BeginFrame(double dt)
    {
        if (_input.Enabled) Move(_rateX * Math.Abs(_rateX) * TurnX * dt, _rateY * Math.Abs(_rateY) * TurnY * dt);
    }

    internal void EndFrame()
    {
        _pressed.Clear();
        _touched = false;
        _moveX = _moveY = 0;
    }

    internal void Release()
    {
        foreach (var action in GameInput.Bindings.Keys) _held[action] = 0;
        _rateX = _rateY = 0;
        _freeLook = false;
        _touched = false;
        _fingers = 0;
        Releases++;
    }
}
