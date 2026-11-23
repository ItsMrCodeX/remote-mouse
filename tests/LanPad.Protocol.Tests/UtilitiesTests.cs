using LanPad.Protocol.Clipboard;
using LanPad.Protocol.Diagnostics;
using LanPad.Protocol.Messages;
using LanPad.Protocol.Power;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class UtilitiesTests
{
    [TestMethod]
    public void El_magic_packet_tiene_102_bytes_y_la_mac_repetida()
    {
        var packet = WakeOnLan.BuildMagicPacket("AA:BB:CC:DD:EE:FF");

        Assert.AreEqual(102, packet.Length);
        CollectionAssert.AreEqual(Enumerable.Repeat((byte)0xFF, 6).ToArray(), packet.Take(6).ToArray());
        for (var i = 0; i < 16; i++)
        {
            CollectionAssert.AreEqual(
                new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF },
                packet.Skip(6 + (i * 6)).Take(6).ToArray());
        }
    }

    [TestMethod]
    [DataRow("AA:BB:CC:DD:EE:FF")]
    [DataRow("aa-bb-cc-dd-ee-ff")]
    [DataRow("AABBCCDDEEFF")]
    [DataRow("aa bb cc dd ee ff")]
    public void La_mac_se_acepta_con_varios_separadores(string mac)
    {
        CollectionAssert.AreEqual(
            new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF },
            WakeOnLan.ParseMac(mac));
    }

    [TestMethod]
    public void Una_mac_invalida_falla_antes_de_enviar()
    {
        Assert.ThrowsExactly<FormatException>(() => WakeOnLan.BuildMagicPacket("AA:BB:CC"));
        Assert.ThrowsExactly<FormatException>(() => WakeOnLan.BuildMagicPacket("GG:BB:CC:DD:EE:FF"));
    }

    [TestMethod]
    public void El_portapapeles_recompone_los_trozos_en_orden()
    {
        var assembler = new ClipboardAssembler();

        Assert.IsNull(assembler.Add(new ClipboardMessage("Hola, ", 0, false)));
        Assert.IsNull(assembler.Add(new ClipboardMessage("pingüino ", 1, false)));
        Assert.AreEqual("Hola, pingüino ñandú", assembler.Add(new ClipboardMessage("ñandú", 2, true)));
    }

    [TestMethod]
    public void Un_trozo_repetido_no_duplica_texto()
    {
        var assembler = new ClipboardAssembler();
        assembler.Add(new ClipboardMessage("A", 0, false));
        Assert.IsNull(assembler.Add(new ClipboardMessage("A", 0, false)));
        Assert.AreEqual("AB", assembler.Add(new ClipboardMessage("B", 1, true)));
    }

    [TestMethod]
    public void Un_salto_de_parte_falla()
    {
        var assembler = new ClipboardAssembler();
        Assert.ThrowsExactly<ProtocolViolationException>(
            () => assembler.Add(new ClipboardMessage("B", 1, true)));
    }

    [TestMethod]
    public void El_tracker_calcula_p95_y_perdida()
    {
        var tracker = new LatencyTracker();
        for (var i = 1; i <= 100; i++)
        {
            tracker.PingSent();
            if (i <= 90)
            {
                tracker.PongReceived(i);
            }
        }

        var snapshot = tracker.Snapshot();
        Assert.AreEqual(86, snapshot.P95Ms, 0.001);
        Assert.AreEqual(45, snapshot.P50Ms, 0.001);
        Assert.AreEqual(0.1, snapshot.LossRatio, 0.0001);
        Assert.AreEqual(90, snapshot.CurrentMs);
    }

    [TestMethod]
    public void Un_tracker_vacio_no_divide_por_cero()
    {
        var snapshot = new LatencyTracker().Snapshot();
        Assert.AreEqual(0, snapshot.P95Ms);
        Assert.AreEqual(0, snapshot.LossRatio);
        Assert.IsNull(snapshot.CurrentMs);
    }
}

