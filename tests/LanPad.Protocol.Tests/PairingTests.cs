using System.Text;
using LanPad.Protocol.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class PairingTests
{
    private static readonly byte[] ClientNonce = "cliente1"u8.ToArray();
    private static readonly byte[] ServerNonce = "servidor"u8.ToArray();

    [TestMethod]
    public void El_pin_es_estable_en_su_ventana_y_rota_al_completar_el_emparejamiento()
    {
        var clock = new FakeClock();
        var manager = new PairingManager(clock.Now, () => new byte[32]);
        var display = manager.EnsurePin();
        StringAssert.Matches(display.Pin, new System.Text.RegularExpressions.Regex("^[0-9]{6}$"));

        var first = manager.Begin("dev-1", "Pixel", ClientNonce);
        var firstPin = manager.Current!.Pin;
        var second = manager.Begin("dev-1", "Pixel", ClientNonce);

        Assert.AreEqual(display.Pin, firstPin);
        Assert.AreEqual(firstPin, manager.Current!.Pin, "El QR y la conexión deben usar el mismo PIN.");
        Assert.IsTrue(second.ExpiresInSeconds > 0);
        Assert.AreEqual(5, first.AttemptsLeft);

        Assert.AreEqual(PairingOutcome.Success, manager.Complete("dev-1", manager.Current!.Pin).Outcome);
        var rotated = manager.EnsurePin();
        Assert.AreNotEqual(firstPin, rotated.Pin);
    }

    [TestMethod]
    public void El_pin_correcto_genera_un_secreto_de_32_bytes()
    {
        var clock = new FakeClock();
        var manager = new PairingManager(clock.Now, () => Enumerable.Repeat((byte)7, 32).ToArray());
        manager.Begin("dev-1", "Pixel", ClientNonce);
        var pin = manager.Current!.Pin;

        var result = manager.Complete("dev-1", pin);

        Assert.AreEqual(PairingOutcome.Success, result.Outcome);
        Assert.AreEqual(32, result.Secret!.Length);
        Assert.IsNull(manager.Current);
    }

    [TestMethod]
    public void Cinco_fallos_bloquean_sesenta_segundos()
    {
        var clock = new FakeClock();
        var manager = new PairingManager(clock.Now, () => new byte[32]);
        var pin = StartAndGetPin(manager, "dev-1");

        for (var i = 4; i >= 1; i--)
        {
            var failure = manager.Complete("dev-1", Wrong(pin));
            Assert.AreEqual(PairingOutcome.PinIncorrect, failure.Outcome);
            Assert.AreEqual(i, failure.AttemptsLeft);
        }

        var blocked = manager.Complete("dev-1", Wrong(pin));
        Assert.AreEqual(PairingOutcome.Locked, blocked.Outcome);
        Assert.AreEqual(0, blocked.AttemptsLeft);
        Assert.AreEqual(60, blocked.RetryAfterSeconds);

        var duringLock = manager.Complete("dev-1", pin);
        Assert.AreEqual(PairingOutcome.Locked, duringLock.Outcome);

        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.AreEqual(PairingOutcome.Locked, manager.Complete("dev-1", pin).Outcome);

        clock.Advance(TimeSpan.FromSeconds(1));
        manager.Begin("dev-1", "Pixel", ClientNonce);
        var afterLock = manager.Complete("dev-1", manager.Current!.Pin);
        Assert.AreEqual(PairingOutcome.Success, afterLock.Outcome);
    }

    [TestMethod]
    public void El_bloqueo_es_por_dispositivo_y_no_por_todos()
    {
        var clock = new FakeClock();
        var manager = new PairingManager(clock.Now, () => new byte[32]);
        var pin1 = StartAndGetPin(manager, "dev-1");
        for (var i = 0; i < 5; i++)
        {
            manager.Complete("dev-1", Wrong(pin1));
        }

        manager.Begin("dev-2", "Otro", ClientNonce);
        var result = manager.Complete("dev-2", manager.Current!.Pin);

        Assert.AreEqual(PairingOutcome.Success, result.Outcome);
    }

    [TestMethod]
    public void Un_pin_caducado_no_sirve()
    {
        var clock = new FakeClock();
        var manager = new PairingManager(clock.Now, () => new byte[32], pinLifetime: TimeSpan.FromMinutes(5));
        var pin = StartAndGetPin(manager, "dev-1");
        clock.Advance(TimeSpan.FromMinutes(5));

        var result = manager.Complete("dev-1", pin);

        Assert.AreEqual(PairingOutcome.Expired, result.Outcome);
    }

    [TestMethod]
    public void La_clave_del_pin_correcto_descifra_la_caja_y_la_erronea_no()
    {
        var key = PairingCrypto.DeriveKey("123456", ClientNonce, ServerNonce);
        var plaintext = Encoding.UTF8.GetBytes("secreto de 32 bytes");
        var aad = PairingCrypto.BuildAad(ClientNonce, ServerNonce);
        var box = PairingCrypto.Seal(key, plaintext, aad);

        CollectionAssert.AreEqual(plaintext, PairingCrypto.Open(key, box.Nonce, box.Ciphertext, aad));

        var wrong = PairingCrypto.DeriveKey("654321", ClientNonce, ServerNonce);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(
            () => PairingCrypto.Open(wrong, box.Nonce, box.Ciphertext, aad));
    }

    [TestMethod]
    public void La_huella_del_receptor_es_estable_y_cambia_solo_con_la_identidad()
    {
        var a = HostIdentity.CreateNew();
        var b = new HostIdentity(a.DeviceId, a.HostKey, a.CreatedAt);
        var c = HostIdentity.CreateNew();

        Assert.AreEqual(a.Fingerprint, b.Fingerprint);
        Assert.AreNotEqual(a.Fingerprint, c.Fingerprint);
        Assert.AreEqual(16, a.Fingerprint.Length);
    }

    private static string StartAndGetPin(PairingManager manager, string deviceId)
    {
        manager.Begin(deviceId, "Pixel", ClientNonce);
        return manager.Current!.Pin;
    }

    private static string Wrong(string pin)
        => pin == "000000" ? "000001" : "000000";

    private sealed class FakeClock
    {
        private DateTimeOffset _now = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
        public DateTimeOffset Now() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }
}

