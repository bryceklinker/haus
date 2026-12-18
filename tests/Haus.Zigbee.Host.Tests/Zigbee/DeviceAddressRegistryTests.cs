using System.Threading.Tasks;
using Haus.Testing.Support;
using Haus.Zigbee.Host.Storage;
using Haus.Zigbee.Host.Tests.Support;
using Haus.Zigbee.Host.Zigbee;
using Haus.Zigbee.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Haus.Zigbee.Host.Tests.Zigbee;

public class DeviceAddressRegistryTests
{
    private readonly IKnownZigbeeDeviceStore _store;
    private readonly DeviceAddressRegistry _registry;

    public DeviceAddressRegistryTests()
    {
        var provider = ServiceProviderFactory.Create();
        _store = provider.GetRequiredService<IKnownZigbeeDeviceStore>();
        _registry = provider.GetRequiredService<DeviceAddressRegistry>();
    }

    [Fact]
    public void TryGetExternalId_UnknownNetworkAddress_ReturnsFalse()
    {
        var found = _registry.TryGetExternalId(0x1234, out _);

        Assert.False(found);
    }

    [Fact]
    public void TryGetExternalId_RegisteredNetworkAddress_ReturnsTrueAndExternalId()
    {
        _registry.Register(new RegisterNetworkAddress("0x00124b0012345678", 0x1234));

        var found = _registry.TryGetExternalId(0x1234, out var externalId);

        Assert.True(found);
        Assert.Equal("0x00124b0012345678", externalId);
    }

    [Fact]
    public void Register_SameNetworkAddressTwice_LatestExternalIdWins()
    {
        _registry.Register(new RegisterNetworkAddress("0xold", 0x1234));
        _registry.Register(new RegisterNetworkAddress("0xnew", 0x1234));

        _registry.TryGetExternalId(0x1234, out var externalId);

        Assert.Equal("0xnew", externalId);
    }

    [Fact]
    public async Task Register_PersistsTheNetworkAddressForFutureRestarts()
    {
        _registry.Register(new RegisterNetworkAddress("0x00124b0012345678", 0x1234));

        await Eventually.AssertAsync(async () =>
        {
            var devices = await _store.GetAllAsync();
            var device = Assert.Single(devices);
            Assert.Equal("0x00124b0012345678", device.ExternalId);
            Assert.Equal((ushort)0x1234, device.NetworkAddress);
        });
    }

    [Fact]
    public async Task RegisterKnownDevice_PersistsEndpointsAndSleepyState()
    {
        var address = new IeeeAddress(1);
        var endpoints = new[] { new ZigbeeEndpoint(1, 0x0104, 0x0100, [0x0000, 0x0006], [0x0019]) };

        _registry.RegisterKnownDevice(
            new RegisterKnownDevice(ExternalIdConverter.ToExternalId(address), 0x1234, endpoints, IsSleepy: true)
        );

        await Eventually.AssertAsync(async () =>
        {
            var devices = await _store.GetAllAsync();
            var device = Assert.Single(devices);
            Assert.Equal(ExternalIdConverter.ToExternalId(address), device.ExternalId);
            Assert.True(device.IsSleepy);
            var persistedEndpoint = Assert.Single(device.Endpoints);
            Assert.Equal((byte)1, persistedEndpoint.EndpointId);
            Assert.Equal(new ushort[] { 0x0000, 0x0006 }, persistedEndpoint.InClusters);
        });
    }

    [Fact]
    public async Task SeedKnownDevice_AddressNotCached_PrimesCacheAndPersistsViaSeed()
    {
        var address = new IeeeAddress(1);

        _registry.SeedKnownDevice(
            new RegisterKnownDevice(ExternalIdConverter.ToExternalId(address), 0x1234, [], IsSleepy: false)
        );

        var found = _registry.TryGetExternalId(0x1234, out var externalId);
        Assert.True(found);
        Assert.Equal(ExternalIdConverter.ToExternalId(address), externalId);
        await Eventually.AssertAsync(async () => Assert.Single(await _store.GetAllAsync()));
    }

    [Fact]
    public void SeedKnownDevice_AddressAlreadyCached_DoesNotOverwriteCachedExternalId()
    {
        _registry.Register(new RegisterNetworkAddress("0xlive", 0x1234));

        _registry.SeedKnownDevice(new RegisterKnownDevice("0xseed", 0x1234, [], IsSleepy: false));

        _registry.TryGetExternalId(0x1234, out var externalId);
        Assert.Equal("0xlive", externalId);
    }

    [Fact]
    public async Task LoadAsync_PrimesTheCacheFromAlreadyPersistedDevices_SoAFreshInstanceResolvesWithoutReregistering()
    {
        var address = new IeeeAddress(1);
        _registry.RegisterKnownDevice(
            new RegisterKnownDevice(ExternalIdConverter.ToExternalId(address), 0x1234, [], IsSleepy: false)
        );
        await Eventually.AssertAsync(async () => Assert.Single(await _store.GetAllAsync()));

        var registryAfterRestart = new DeviceAddressRegistry(_store, NullLogger<DeviceAddressRegistry>.Instance);
        await registryAfterRestart.LoadAsync();

        var found = registryAfterRestart.TryGetExternalId(0x1234, out var externalId);
        Assert.True(found);
        Assert.Equal(ExternalIdConverter.ToExternalId(address), externalId);
    }

    [Fact]
    public void TryGetKnownDevice_UnknownExternalId_ReturnsFalse()
    {
        var found = _registry.TryGetKnownDevice("0xunknown", out _);

        Assert.False(found);
    }

    [Fact]
    public void TryGetKnownDevice_RegisteredKnownDevice_ReturnsTrueAndTheFullRecord()
    {
        var endpoints = new[] { new ZigbeeEndpoint(1, 0x0104, 0x0100, [0x0000, 0x0006], [0x0019]) };

        _registry.RegisterKnownDevice(new RegisterKnownDevice("0x1", 0x1234, endpoints, IsSleepy: true));

        var found = _registry.TryGetKnownDevice("0x1", out var record);

        Assert.True(found);
        Assert.Equal("0x1", record!.ExternalId);
        Assert.Equal((ushort)0x1234, record.NetworkAddress);
        Assert.True(record.IsSleepy);
        Assert.Equal(endpoints, record.Endpoints);
    }

    [Fact]
    public void TryGetKnownDevice_SeededKnownDevice_ReturnsTrueAndTheFullRecord()
    {
        _registry.SeedKnownDevice(new RegisterKnownDevice("0x1", 0x1234, [], IsSleepy: true));

        var found = _registry.TryGetKnownDevice("0x1", out var record);

        Assert.True(found);
        Assert.Equal((ushort)0x1234, record!.NetworkAddress);
    }

    [Fact]
    public void Register_ExistingKnownDevice_UpdatesTheNetworkAddressButKeepsItsEndpointsAndSleepyState()
    {
        var endpoints = new[] { new ZigbeeEndpoint(1, 0x0104, 0x0100, [0x0000, 0x0006], [0x0019]) };
        _registry.RegisterKnownDevice(new RegisterKnownDevice("0x1", 0x1234, endpoints, IsSleepy: true));

        _registry.Register(new RegisterNetworkAddress("0x1", 0x5678));

        var found = _registry.TryGetKnownDevice("0x1", out var record);
        Assert.True(found);
        Assert.Equal((ushort)0x5678, record!.NetworkAddress);
        Assert.True(record.IsSleepy);
        Assert.Equal(endpoints, record.Endpoints);
    }

    [Fact]
    public async Task LoadAsync_PrimesTheForwardLookupFromAlreadyPersistedDevices()
    {
        var address = new IeeeAddress(1);
        _registry.RegisterKnownDevice(
            new RegisterKnownDevice(ExternalIdConverter.ToExternalId(address), 0x1234, [], IsSleepy: true)
        );
        await Eventually.AssertAsync(async () => Assert.Single(await _store.GetAllAsync()));

        var registryAfterRestart = new DeviceAddressRegistry(_store, NullLogger<DeviceAddressRegistry>.Instance);
        await registryAfterRestart.LoadAsync();

        var found = registryAfterRestart.TryGetKnownDevice(ExternalIdConverter.ToExternalId(address), out var record);
        Assert.True(found);
        Assert.Equal((ushort)0x1234, record!.NetworkAddress);
        Assert.True(record.IsSleepy);
    }
}
