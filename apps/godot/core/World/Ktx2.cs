namespace Echolot.Core.World;

/// <summary>What the header of a .ktx2 file says about the maps of the bodies (Basis Universal, ETC1S).</summary>
public static class Ktx2
{
    /// <summary>Where the header says at which byte the description of the format begins.</summary>
    private const int Description = 48;
    /// <summary>From there to the kind of the first channel: total size, head of the block, place and length of the sample.</summary>
    private const int Channel = 4 + 24 + 3;
    private const byte Rgb = 0, Red = 3, Mask = 15;

    /// <summary>
    /// Calls a map with one channel one with three. The colours in it are grey anyway, so red stays the same. Godot 4.8 can only unpack the first
    /// kind for chips that know BC4 and refuses it on phones ("Unsupported format 0"); the second becomes ETC2 there, half a byte per pixel.
    /// </summary>
    /// <returns>True if something was changed.</returns>
    public static bool GreyAsColour(Span<byte> file)
    {
        if (file.Length < Description + 4) return false;
        var at = BitConverter.ToUInt32(file[Description..]) + (long)Channel;
        if (at >= file.Length || (file[(int)at] & Mask) != Red) return false;
        file[(int)at] = (byte)((file[(int)at] & ~Mask) | Rgb);
        return true;
    }
}
