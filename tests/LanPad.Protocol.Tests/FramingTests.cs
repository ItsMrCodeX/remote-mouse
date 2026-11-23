using LanPad.Protocol.Framing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class FramingTests
{
    [TestMethod]
    public async Task Un_frame_hace_round_trip_con_su_tipo_y_payload()
    {
        await using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, FrameType.PointerMove, new byte[] { 1, 2, 3, 4 });

        stream.Position = 0;
        var frame = await FrameCodec.ReadAsync(stream);

        Assert.IsNotNull(frame);
        Assert.AreEqual(FrameType.PointerMove, frame.Type);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, frame.Payload);
    }

    [TestMethod]
    public async Task Un_frame_de_payload_vacio_se_lee_sin_error()
    {
        await using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, FrameType.Ping, ReadOnlyMemory<byte>.Empty);
        stream.Position = 0;

        var frame = await FrameCodec.ReadAsync(stream);

        Assert.IsNotNull(frame);
        Assert.AreEqual(0, frame.Payload.Length);
    }

    [TestMethod]
    public async Task Una_longitud_mayor_de_65536_cierra_la_conexion_sin_reservar_el_payload()
    {
        await using var stream = new MemoryStream();
        await stream.WriteAsync(new byte[] { 0x00, 0x01, 0x00, 0x01, 0x0A });
        stream.Position = 0;

        await Assert.ThrowsExactlyAsync<FrameTooLargeException>(async () => await FrameCodec.ReadAsync(stream));
    }

    [TestMethod]
    public async Task Un_frame_truncado_en_la_cabecera_falla()
    {
        await using var stream = new MemoryStream(new byte[] { 0x00, 0x00 });
        await Assert.ThrowsExactlyAsync<EndOfStreamException>(async () => await FrameCodec.ReadAsync(stream));
    }

    [TestMethod]
    public async Task Un_frame_truncado_en_el_payload_falla_en_vez_de_entregar_medio_frame()
    {
        await using var stream = new MemoryStream(new byte[] { 0x00, 0x00, 0x00, 0x05, 0x01, 0x02 });
        await Assert.ThrowsExactlyAsync<EndOfStreamException>(async () => await FrameCodec.ReadAsync(stream));
    }

    [TestMethod]
    public async Task Un_frame_partido_entre_dos_lecturas_se_recompone()
    {
        var payload = Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray();
        await using var source = new MemoryStream();
        await FrameCodec.WriteAsync(source, FrameType.Text, payload);
        var bytes = source.ToArray();

        await using var partido = new ChunkedStream(bytes, 7);
        var frame = await FrameCodec.ReadAsync(partido);

        Assert.IsNotNull(frame);
        CollectionAssert.AreEqual(payload, frame.Payload);
    }

    private sealed class ChunkedStream(byte[] data, int chunkSize) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
            => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var available = Math.Min(Math.Min(buffer.Length, chunkSize), data.Length - _position);
            if (available <= 0)
            {
                return 0;
            }

            data.AsSpan(_position, available).CopyTo(buffer);
            _position += available;
            return available;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Read(buffer.Span));

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

