using System;
using System.IO;
using Concentus.Oggfile;
using Concentus.Structs;

namespace Zap.Host
{
    /// <summary>
    /// Notas de voz do WhatsApp sao Ogg/Opus, formato que o Windows Phone 8.1 nao toca. Descodifica-se aqui
    /// (Concentus, C# puro, sem codigo nativo) para um WAV PCM de 16 bits que o MediaElement toca.
    /// </summary>
    public static class OpusVoice
    {
        private const int SampleRate = 16000;   // as notas de voz sao mono a 16 kHz; o descodificador reamostra se vier outra taxa

        public static bool LooksLikeOgg(byte[] data)
        {
            return data != null && data.Length > 4 && data[0] == (byte)'O' && data[1] == (byte)'g' && data[2] == (byte)'g' && data[3] == (byte)'S';
        }

        /// <summary>Ogg/Opus -> WAV mono 16 kHz 16 bits.</summary>
        public static byte[] OggToWav(byte[] ogg)
        {
            if (!LooksLikeOgg(ogg)) throw new InvalidDataException("Nao e um ficheiro Ogg.");

            // decoded at 48 kHz: Concentus gives silence when a 48 kHz note (WhatsApp's) is decoded straight to 16 kHz;
            // then averaged down 3:1 to 16 kHz, so the WAV stays small (voice has nothing above 8 kHz)
            OpusDecoder decoder = OpusDecoder.Create(48000, 1);
            OpusOggReadStream reader = new OpusOggReadStream(decoder, new MemoryStream(ogg, false));

            MemoryStream pcm = new MemoryStream();
            int sum = 0, n = 0;
            while (reader.HasNextPacket)
            {
                short[] packet = reader.DecodeNextPacket();
                if (packet == null) continue;
                for (int i = 0; i < packet.Length; i++)
                {
                    sum += packet[i];
                    if (++n < 3) continue;
                    int v = sum / 3;
                    sum = 0; n = 0;
                    pcm.WriteByte((byte)(v & 0xFF));
                    pcm.WriteByte((byte)((v >> 8) & 0xFF));
                }
            }

            int dataLength = (int)pcm.Length;
            if (dataLength == 0) throw new InvalidDataException("O audio nao tem amostras.");

            MemoryStream wav = new MemoryStream(44 + dataLength);
            BinaryWriter w = new BinaryWriter(wav);
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
            w.Write(36 + dataLength);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            w.Write(16);                    // tamanho do bloco fmt
            w.Write((short)1);              // PCM
            w.Write((short)1);              // mono
            w.Write(SampleRate);
            w.Write(SampleRate * 2);        // bytes por segundo
            w.Write((short)2);              // alinhamento
            w.Write((short)16);             // bits por amostra
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
            w.Write(dataLength);
            w.Write(pcm.ToArray(), 0, dataLength);
            w.Flush();
            return wav.ToArray();
        }

        /// <summary>
        /// WAV PCM de 16 bits (qualquer taxa, mono ou estereo) -> Ogg/Opus mono a 16 kHz, o formato das notas de voz.
        /// Devolve tambem a duracao em segundos.
        /// </summary>
        public static byte[] WavToOgg(byte[] wav, out int seconds)
        {
            seconds = 0;
            if (wav == null || wav.Length < 44 || wav[0] != (byte)'R' || wav[8] != (byte)'W') throw new InvalidDataException("Nao e um ficheiro WAV.");

            int channels = 1, rate = SampleRate, bits = 16, dataAt = -1, dataLength = 0;
            int at = 12;
            while (at + 8 <= wav.Length)
            {
                string id = "" + (char)wav[at] + (char)wav[at + 1] + (char)wav[at + 2] + (char)wav[at + 3];
                int size = BitConverter.ToInt32(wav, at + 4);
                if (id == "fmt ")
                {
                    channels = BitConverter.ToInt16(wav, at + 10);
                    rate = BitConverter.ToInt32(wav, at + 12);
                    bits = BitConverter.ToInt16(wav, at + 22);
                }
                else if (id == "data")
                {
                    dataAt = at + 8;
                    dataLength = Math.Min(size < 0 ? int.MaxValue : size, wav.Length - dataAt);
                    break;
                }
                at += 8 + size + (size & 1);
            }
            if (dataAt < 0 || bits != 16 || channels < 1 || rate < 4000) throw new InvalidDataException("WAV sem audio PCM de 16 bits.");

            // mono
            int frames = dataLength / (2 * channels);
            short[] mono = new short[frames];
            for (int i = 0; i < frames; i++)
            {
                int sum = 0;
                for (int c = 0; c < channels; c++) sum += BitConverter.ToInt16(wav, dataAt + (i * channels + c) * 2);
                mono[i] = (short)(sum / channels);
            }

            // 16 kHz (interpolacao linear: chega para voz)
            short[] samples = mono;
            if (rate != SampleRate)
            {
                int count = (int)((long)frames * SampleRate / rate);
                samples = new short[count];
                for (int i = 0; i < count; i++)
                {
                    double position = (double)i * rate / SampleRate;
                    int a = (int)position;
                    int b = Math.Min(a + 1, frames - 1);
                    double t = position - a;
                    samples[i] = (short)(mono[a] * (1 - t) + mono[b] * t);
                }
            }
            if (samples.Length < SampleRate / 4) throw new InvalidDataException("Gravacao curta demais.");
            seconds = Math.Max(1, samples.Length / SampleRate);

            OpusEncoder encoder = OpusEncoder.Create(SampleRate, 1, Concentus.Enums.OpusApplication.OPUS_APPLICATION_VOIP);
            encoder.Bitrate = 20000;
            MemoryStream ogg = new MemoryStream();
            OpusOggWriteStream writer = new OpusOggWriteStream(encoder, ogg);
            writer.WriteSamples(samples, 0, samples.Length);
            writer.Finish();
            return ogg.ToArray();
        }
    }
}
