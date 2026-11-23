using System.Net;
using System.Net.NetworkInformation;
using LanPad.Protocol.Network;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class NetworkInventoryTests
{
    private static NetworkInventory BuildInventory()
        => new(new FakeNetworkSource(
        [
            new RawNetworkInterface("1", "Ethernet", "Intel(R) Ethernet Connection", NetworkInterfaceType.Ethernet,
                OperationalStatus.Up, [new RawUnicastAddress(IPAddress.Parse("192.168.1.10"), IPAddress.Parse("255.255.255.0"))]),
            new RawNetworkInterface("2", "Wi-Fi", "Intel Wi-Fi 6 AX201", NetworkInterfaceType.Wireless80211,
                OperationalStatus.Up, [new RawUnicastAddress(IPAddress.Parse("10.0.0.5"), IPAddress.Parse("255.255.255.0"))]),
            new RawNetworkInterface("3", "vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet,
                OperationalStatus.Up, [new RawUnicastAddress(IPAddress.Parse("172.28.0.1"), IPAddress.Parse("255.255.240.0"))]),
            new RawNetworkInterface("4", "Tailscale", "Tailscale Tunnel", NetworkInterfaceType.Tunnel,
                OperationalStatus.Up, [new RawUnicastAddress(IPAddress.Parse("100.64.0.8"), IPAddress.Parse("255.255.255.255"))]),
            new RawNetworkInterface("5", "Loopback", "Loopback Pseudo-Interface", NetworkInterfaceType.Loopback,
                OperationalStatus.Up, [new RawUnicastAddress(IPAddress.Loopback, IPAddress.Parse("255.0.0.0"))])
        ]));

    [TestMethod]
    public void Inventario_enumera_las_ipv4_no_loopback_y_marca_las_virtuales()
    {
        var addresses = BuildInventory().GetAddresses();

        Assert.AreEqual(4, addresses.Count);
        Assert.IsTrue(addresses.Single(a => a.InterfaceName == "vEthernet (WSL)").IsVirtual);
        Assert.IsTrue(addresses.Single(a => a.InterfaceName == "Tailscale").IsVirtual);
        Assert.IsFalse(addresses.Single(a => a.InterfaceName == "Ethernet").IsVirtual);
        Assert.IsFalse(addresses.Any(a => a.Address.Equals(IPAddress.Loopback)));
    }

    [TestMethod]
    public void Cada_ip_tiene_su_broadcast_dirigido()
    {
        var addresses = BuildInventory().GetAddresses();

        Assert.AreEqual(IPAddress.Parse("192.168.1.255"), addresses.Single(a => a.InterfaceName == "Ethernet").Broadcast);
        Assert.AreEqual(IPAddress.Parse("10.0.0.255"), addresses.Single(a => a.InterfaceName == "Wi-Fi").Broadcast);
        Assert.AreEqual(IPAddress.Parse("172.28.15.255"), addresses.Single(a => a.InterfaceName == "vEthernet (WSL)").Broadcast);
    }

    [TestMethod]
    public void El_plan_de_descubrimiento_incluye_limited_broadcast_y_un_dirigido_por_ip()
    {
        var targets = BuildInventory().BuildBroadcastTargets();

        CollectionAssert.Contains(targets.Select(t => t.ToString()).ToList(), "255.255.255.255:47821");
        CollectionAssert.Contains(targets.Select(t => t.ToString()).ToList(), "192.168.1.255:47821");
        CollectionAssert.Contains(targets.Select(t => t.ToString()).ToList(), "10.0.0.255:47821");
    }

    [TestMethod]
    public void La_ip_de_entrada_manda_sobre_la_primera_de_la_lista()
    {
        var addresses = BuildInventory().GetAddresses();
        var elegida = LocalAddressResolver.ResolveAdvertisedAddress(
            IPAddress.Parse("10.0.0.5"),
            addresses,
            IPAddress.Parse("10.0.0.44"));

        Assert.AreEqual(IPAddress.Parse("10.0.0.5"), elegida);
    }

    [TestMethod]
    public void Sin_ip_de_entrada_se_elige_la_de_la_misma_subred_del_cliente()
    {
        var addresses = BuildInventory().GetAddresses();
        var elegida = LocalAddressResolver.ResolveAdvertisedAddress(
            IPAddress.Any,
            addresses,
            IPAddress.Parse("192.168.1.44"));

        Assert.AreEqual(IPAddress.Parse("192.168.1.10"), elegida);
    }

    [TestMethod]
    public void Una_interfaz_caida_no_entra_en_el_plan_de_broadcast()
    {
        var inventory = new NetworkInventory(new FakeNetworkSource(
        [
            new RawNetworkInterface("1", "Ethernet", "Intel", NetworkInterfaceType.Ethernet, OperationalStatus.Down,
                [new RawUnicastAddress(IPAddress.Parse("192.168.0.10"), IPAddress.Parse("255.255.255.0"))])
        ]));

        Assert.AreEqual(0, inventory.BuildBroadcastTargets().Count);
    }

    [TestMethod]
    public void Una_mascara_no_contigua_no_rompe_el_calculo()
    {
        var inventory = new NetworkInventory(new FakeNetworkSource(
        [
            new RawNetworkInterface("1", "Rara", "Rara", NetworkInterfaceType.Ethernet, OperationalStatus.Up,
                [new RawUnicastAddress(IPAddress.Parse("192.168.1.10"), IPAddress.Parse("255.0.255.0"))])
        ]));

        var info = inventory.GetAddresses().Single();
        Assert.AreEqual(16, info.PrefixLength);
        Assert.IsNotNull(info.Broadcast);
    }

    private sealed class FakeNetworkSource(IReadOnlyList<RawNetworkInterface> interfaces) : INetworkInterfaceSource
    {
        public IReadOnlyList<RawNetworkInterface> Read() => interfaces;
    }
}

