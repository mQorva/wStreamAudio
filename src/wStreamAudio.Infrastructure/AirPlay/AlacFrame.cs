namespace wStreamAudio.Infrastructure.AirPlay;

/// <summary>
/// Verpackt PCM als unkomprimierten ALAC-Block. Jeder AirPlay-1-Empfänger versteht ALAC,
/// und der Block lässt sich ohne Encoder erzeugen: Kopf, Samples und Endmarke hintereinander.
/// </summary>
internal static class AlacFrame
{
    public static byte[] Encode(ReadOnlySpan<byte> pcm16LeStereo)
    {
        var frames = pcm16LeStereo.Length / 4;
        const int headerBits = 3 + 4 + 12 + 1 + 2 + 1 + 32;
        var output = new byte[(headerBits + frames * 32 + 3 + 7) / 8];
        var position = 0;

        void Write(uint value, int bits)
        {
            for (var bit = bits - 1; bit >= 0; bit--, position++)
            {
                if ((value >> bit & 1) != 0) output[position >> 3] |= (byte)(0x80 >> (position & 7));
            }
        }

        Write(1, 3);             // Stereopaar
        Write(0, 4 + 12);        // Instanz, unbenutzt
        Write(1, 1);             // Blocklänge folgt
        Write(0, 2);             // keine abgetrennten Bytes
        Write(1, 1);             // unkomprimiert
        Write((uint)frames, 32);
        for (var i = 0; i < frames * 4; i += 2) Write((uint)(pcm16LeStereo[i + 1] << 8 | pcm16LeStereo[i]), 16);
        Write(7, 3);             // Ende
        return output;
    }
}
