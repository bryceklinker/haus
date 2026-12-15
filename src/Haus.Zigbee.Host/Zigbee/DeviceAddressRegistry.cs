using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Haus.Zigbee.Host.Storage;
using Microsoft.Extensions.Logging;

namespace Haus.Zigbee.Host.Zigbee;

// The in-memory cache (networkAddress -> externalId) stays the only thing the attribute-report hot
// path (DeviceEventMapper.Map, ZigbeeDiagnosticsPublisher) ever reads, synchronously, with no DB
// round trip. Every write-through to the store runs detached (Forget), so a slow or failing
// persist never blocks or breaks the join/discovery flow that triggered it -- durability is a
// best-effort side effect of registration here, not a precondition for it.
public class DeviceAddressRegistry(IKnownZigbeeDeviceStore store, ILogger<DeviceAddressRegistry> logger)
{
    private readonly ConcurrentDictionary<ushort, string> _externalIdsByNetworkAddress = new();

    // The outbound command path (ZigbeeOutboundRelay) needs the reverse direction -- given a
    // device it already knows the ExternalId of, where (network address + endpoints) to route a
    // command to -- which the network-address-keyed cache above can't answer.
    private readonly ConcurrentDictionary<string, KnownZigbeeDeviceRecord> _knownDevicesByExternalId = new();

    // Primes the cache from durable storage so devices that haven't re-announced since a restart
    // still resolve immediately on their next attribute report, instead of logging "no known
    // device" until they rejoin. Called once at host startup, after migrate-on-boot.
    public async Task LoadAsync(CancellationToken token = default)
    {
        var devices = await store.GetAllAsync(token);
        foreach (var device in devices)
        {
            _externalIdsByNetworkAddress[device.NetworkAddress] = device.ExternalId;
            _knownDevicesByExternalId[device.ExternalId] = device;
        }
    }

    public void Register(RegisterNetworkAddress args)
    {
        _externalIdsByNetworkAddress[args.NetworkAddress] = args.ExternalId;
        _knownDevicesByExternalId.AddOrUpdate(
            args.ExternalId,
            _ => new KnownZigbeeDeviceRecord(args.ExternalId, args.NetworkAddress, [], IsSleepy: false),
            (_, existing) => existing with { NetworkAddress = args.NetworkAddress }
        );
        Forget(PersistNetworkAddressAsync(args));
    }

    // Used by callers that already have the full joined/known-device info (a fresh join, or a
    // backfilled/synced already-known device), so endpoints and sleepy classification are
    // persisted alongside the address rather than only the address itself.
    public void RegisterKnownDevice(RegisterKnownDevice args)
    {
        _externalIdsByNetworkAddress[args.NetworkAddress] = args.ExternalId;
        _knownDevicesByExternalId[args.ExternalId] = new KnownZigbeeDeviceRecord(
            args.ExternalId,
            args.NetworkAddress,
            args.Endpoints,
            args.IsSleepy
        );
        Forget(PersistKnownDeviceAsync(args));
    }

    // Primes the cache only if absent and persists via the store's insert-if-absent path, so a
    // live-discovered record always wins over a later seed.
    public void SeedKnownDevice(RegisterKnownDevice args)
    {
        _externalIdsByNetworkAddress.TryAdd(args.NetworkAddress, args.ExternalId);
        _knownDevicesByExternalId.TryAdd(
            args.ExternalId,
            new KnownZigbeeDeviceRecord(args.ExternalId, args.NetworkAddress, args.Endpoints, args.IsSleepy)
        );
        Forget(PersistSeedAsync(args));
    }

    public bool TryGetExternalId(ushort networkAddress, [MaybeNullWhen(false)] out string externalId)
    {
        return _externalIdsByNetworkAddress.TryGetValue(networkAddress, out externalId);
    }

    public bool TryGetKnownDevice(string externalId, [MaybeNullWhen(false)] out KnownZigbeeDeviceRecord record)
    {
        return _knownDevicesByExternalId.TryGetValue(externalId, out record);
    }

    private async Task PersistNetworkAddressAsync(RegisterNetworkAddress args)
    {
        try
        {
            await store.UpsertNetworkAddressAsync(args);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Failed to persist network address for {@ExternalId}", args.ExternalId);
        }
    }

    private async Task PersistKnownDeviceAsync(RegisterKnownDevice args)
    {
        try
        {
            await store.UpsertAsync(args);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Failed to persist known device state for {@ExternalId}", args.ExternalId);
        }
    }

    private async Task PersistSeedAsync(RegisterKnownDevice args)
    {
        try
        {
            await store.SeedIfAbsentAsync(args);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Failed to persist seeded known device state for {@ExternalId}", args.ExternalId);
        }
    }

    // Each registration's persistence write runs detached off the caller (Register/RegisterKnownDevice
    // stay synchronous so every existing join/attribute-report call site is unaffected), so a faulted
    // task must be observed here rather than surfacing later as an unobserved-task exception.
    private static void Forget(Task task)
    {
        task.ContinueWith(
            _ => { },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }
}
