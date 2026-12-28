using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// Fingers on a picture that fills the screen (map, photo mode): one of them taps or drags, two of them pull apart. Menus know only the first finger,
/// so these come from the events of the glass itself.
/// </summary>
public sealed class PictureHand
{
    private int _a = -1, _b = -1;
    private Vector2 _atA, _atB, _from;
    private bool _moved;

    /// <summary>How far one may tremble and still tap, px.</summary>
    public float Slop { get; set; } = 8;
    /// <summary>A finger may begin here; elsewhere there is something to press.</summary>
    public Func<Vector2, bool>? Free { get; set; }
    public Action<Vector2>? Tapped { get; set; }
    /// <summary>One finger has moved by so much.</summary>
    public Action<Vector2>? Dragged { get; set; }
    /// <summary>Two fingers: how much further apart they are, the middle between them, how far it has moved. True = they are done and have to be lifted.</summary>
    public Func<float, Vector2, Vector2, bool>? Pinched { get; set; }

    /// <summary>Forgets the fingers that are down.</summary>
    public void LetGo()
    {
        _a = _b = -1;
        _moved = false;
    }

    /// <summary>Takes an event of the glass; true if it was for the picture.</summary>
    public bool Take(InputEvent e)
    {
        switch (e)
        {
            case InputEventScreenTouch { Pressed: true } down when Free?.Invoke(down.Position) != false:
                if (_a < 0 && _b < 0)
                {
                    (_a, _atA, _from, _moved) = (down.Index, down.Position, down.Position, false);
                    return true;
                }
                if (_a >= 0 && _b < 0)
                {
                    (_b, _atB, _moved) = (down.Index, down.Position, true);
                    return true;
                }
                return false;
            case InputEventScreenTouch { Pressed: false } up when up.Index == _a || up.Index == _b:
                var tap = up.Index == _a && _b < 0 && !_moved && !up.Canceled;
                // The finger that stays goes on alone.
                if (up.Index == _a) (_a, _atA) = (_b, _atB);
                _b = -1;
                if (tap) Tapped?.Invoke(up.Position);
                return true;
            case InputEventScreenDrag drag when drag.Index == _a || drag.Index == _b:
                Move(drag);
                return true;
            default:
                return false;
        }
    }

    private void Move(InputEventScreenDrag e)
    {
        if (_b < 0)
        {
            var way = e.Position - _atA;
            _atA = e.Position;
            if (!_moved && e.Position.DistanceTo(_from) <= Slop) return;
            _moved = true;
            Dragged?.Invoke(way);
            return;
        }
        var (span, middle) = (_atA.DistanceTo(_atB), (_atA + _atB) / 2);
        if (e.Index == _a) _atA = e.Position;
        else _atB = e.Position;
        var now = (_atA + _atB) / 2;
        // Very close to each other they would jump.
        var factor = span > Slop ? _atA.DistanceTo(_atB) / span : 1;
        if (Pinched?.Invoke(factor, now, now - middle) == true) LetGo();
    }
}
