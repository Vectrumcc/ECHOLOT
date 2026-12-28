namespace Echolot.Core.Ui;

/// <summary>
/// How a long page follows a finger, and runs on when it is flicked. A finger that hardly moves presses what lies under it, one that goes to the side
/// belongs to a slider; everything else scrolls.
/// </summary>
public sealed class Glide
{
    /// <summary>Time in which a running page loses two thirds of its speed, s.</summary>
    private const double Friction = 0.32;
    /// <summary>How long the speed of the finger is remembered, s.</summary>
    private const double Memory = 0.035;

    private enum State { Rest, Down, Drag, Aside, Run }

    private State _state;
    private double _x, _y, _moved, _speed;

    /// <summary>Way of a finger that still counts as standing still, px.</summary>
    public double Slop { get; set; }

    /// <summary>The page follows the finger; nothing is pressed any more.</summary>
    public bool Dragging => _state == State.Drag;
    /// <summary>The finger has gone to the side.</summary>
    public bool Aside => _state == State.Aside;
    /// <summary>The page runs on by itself.</summary>
    public bool Running => _state == State.Run;
    /// <summary>This finger has stopped a running page: that is all it wanted.</summary>
    public bool Caught { get; private set; }

    public void Down()
    {
        Caught = Running;
        _state = State.Down;
        _x = _y = _moved = _speed = 0;
    }

    /// <summary>The finger has moved by so many px.</summary>
    /// <returns>How far the page follows now.</returns>
    public double Move(double x, double y)
    {
        if (_state == State.Drag)
        {
            _moved += y;
            return y;
        }
        if (_state != State.Down) return 0;
        _x += x;
        _y += y;
        if (Math.Max(Math.Abs(_x), Math.Abs(_y)) <= Slop) return 0;
        if (Math.Abs(_x) > Math.Abs(_y))
        {
            _state = State.Aside;
            return 0;
        }
        _state = State.Drag;
        var over = _y - Math.Sign(_y) * Slop;
        _moved += over;
        return over;
    }

    public void Up()
    {
        // Slower than five slops per second nobody means it.
        _state = _state == State.Drag && Math.Abs(_speed) > 5 * Slop ? State.Run : State.Rest;
        if (_state == State.Rest) _speed = 0;
    }

    public void Stop()
    {
        _state = State.Rest;
        _speed = 0;
    }

    /// <summary>Once per frame.</summary>
    /// <returns>How far a running page moves, px.</returns>
    public double Tick(double dt)
    {
        if (dt <= 0) return 0;
        if (_state == State.Drag)
        {
            _speed += (_moved / dt - _speed) * (1 - Math.Exp(-dt / Memory));
            _moved = 0;
            return 0;
        }
        if (_state != State.Run) return 0;
        var left = Math.Exp(-dt / Friction);
        var step = _speed * Friction * (1 - left);
        _speed *= left;
        if (Math.Abs(_speed) < Slop) Stop();
        return step;
    }
}
