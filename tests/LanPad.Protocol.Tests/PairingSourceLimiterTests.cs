using LanPad.Protocol.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class PairingSourceLimiterTests
{
    [TestMethod]
    public void Diez_fallos_desde_la_misma_ip_bloquean_un_minuto()
    {
        var now = new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
        var limiter = new PairingSourceLimiter(() => now);

        for (var i = 0; i < 9; i++)
        {
            Assert.IsFalse(limiter.RegisterFailure("192.168.1.50"));
        }

        Assert.IsTrue(limiter.RegisterFailure("192.168.1.50"));
        Assert.IsTrue(limiter.IsBlocked("192.168.1.50", out var retry));
        Assert.AreEqual(60, retry);
        Assert.IsFalse(limiter.IsBlocked("192.168.1.51", out _));

        now = now.AddSeconds(60);
        Assert.IsFalse(limiter.IsBlocked("192.168.1.50", out _));
    }

    [TestMethod]
    public void Un_emparejamiento_correcto_limpia_el_contador_de_la_ip()
    {
        var limiter = new PairingSourceLimiter();
        for (var i = 0; i < 8; i++)
        {
            limiter.RegisterFailure("10.0.0.9");
        }

        limiter.Reset("10.0.0.9");
        for (var i = 0; i < 9; i++)
        {
            Assert.IsFalse(limiter.RegisterFailure("10.0.0.9"));
        }
    }
}
