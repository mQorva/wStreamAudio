using System.Runtime.InteropServices;

namespace wStreamAudio.Infrastructure.Audio;

/// <summary>Wandelt 16-bit-Stereo blockweise in eine andere Abtastrate. Der Übergang zwischen Blöcken bleibt lückenlos.</summary>
public sealed class LinearResampler
{
    private short _lastLeft, _lastRight;
    private double _position;

    public byte[] Process(ReadOnlySpan<byte> pcm, int fromRate, int toRate)
    {
        if (fromRate == toRate) return pcm.ToArray();
        var source = MemoryMarshal.Cast<byte, short>(pcm);
        var frames = source.Length / 2;
        if (frames == 0) return [];

        var step = (double)fromRate / toRate;
        var output = new List<short>((int)(frames / step + 2) * 2);
        // Position -1 steht für das letzte Sample des vorigen Blocks.
        while (_position < frames - 1)
        {
            var index = (int)Math.Floor(_position);
            var fraction = _position - index;
            var left = index < 0 ? _lastLeft : source[index * 2];
            var right = index < 0 ? _lastRight : source[index * 2 + 1];
            output.Add((short)(left + (source[(index + 1) * 2] - left) * fraction));
            output.Add((short)(right + (source[(index + 1) * 2 + 1] - right) * fraction));
            _position += step;
        }
        _position -= frames;
        _lastLeft = source[(frames - 1) * 2];
        _lastRight = source[(frames - 1) * 2 + 1];
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(output)).ToArray();
    }
}
