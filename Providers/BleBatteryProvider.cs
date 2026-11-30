using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace ControllerHub.Providers
{
    public sealed class BleBatteryReading
    {
        public string DeviceId { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public int Percent { get; init; }
        public bool IsConnected { get; init; }
        public DateTime UpdatedUtc { get; init; }
    }

    /// <summary>
    /// Improved Xbox / BLE gamepad battery detection ported from XBatteryStatus
    /// (BLE GATT Battery Service 0x180F / Characteristic 0x2A19).
    /// </summary>
    public sealed class BleBatteryProvider : IDisposable
    {
        private static readonly Guid BatteryServiceUuid = new("0000180f-0000-1000-8000-00805f9b34fb");
        private static readonly Guid BatteryLevelCharUuid = new("00002a19-0000-1000-8000-00805f9b34fb");

        private sealed class TrackedBleGamepad : IDisposable
        {
            public required BluetoothLEDevice Device { get; init; }
            public required GattCharacteristic Characteristic { get; init; }
            public int? LastPercent { get; set; }
            public DateTime UpdatedUtc { get; set; }
            public void Dispose() => Device.Dispose();
        }

        private readonly ConcurrentDictionary<string, TrackedBleGamepad> _devices = new();
        private readonly SemaphoreSlim _scanLock = new(1, 1);
        private DateTime _lastDiscoveryUtc = DateTime.MinValue;
        private DateTime _lastPollUtc = DateTime.MinValue;
        private bool _disposed;

        public IReadOnlyList<BleBatteryReading> GetConnectedReadings()
        {
            return _devices.Values
                .Where(d => d.Device.ConnectionStatus == BluetoothConnectionStatus.Connected && d.LastPercent.HasValue)
                .Select(d => new BleBatteryReading
                {
                    DeviceId = d.Device.DeviceId,
                    Name = string.IsNullOrWhiteSpace(d.Device.Name) ? "Bluetooth Gamepad" : d.Device.Name,
                    Percent = d.LastPercent!.Value,
                    IsConnected = true,
                    UpdatedUtc = d.UpdatedUtc
                })
                .ToList();
        }

        public void TriggerBackgroundRefreshIfNeeded()
        {
            if (_disposed) return;

            var now = DateTime.UtcNow;
            if ((now - _lastDiscoveryUtc).TotalSeconds >= 15)
            {
                _lastDiscoveryUtc = now;
                _ = Task.Run(DiscoverAndPollAsync);
            }
            else if ((now - _lastPollUtc).TotalSeconds >= 5)
            {
                _lastPollUtc = now;
                _ = Task.Run(PollKnownDevicesAsync);
            }
        }

        private async Task DiscoverAndPollAsync()
        {
            if (!await _scanLock.WaitAsync(0))
                return;

            try
            {
                var selector = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
                var infos = await DeviceInformation.FindAllAsync(selector);

                foreach (var info in infos)
                {
                    if (_disposed) break;
                    if (_devices.ContainsKey(info.Id)) continue;

                    try
                    {
                        var ble = await BluetoothLEDevice.FromIdAsync(info.Id);
                        if (ble == null) continue;

                        if (ble.Appearance.SubCategory != BluetoothLEAppearanceSubcategories.Gamepad)
                        {
                            ble.Dispose();
                            continue;
                        }

                        var serviceResult = await ble.GetGattServicesForUuidAsync(BatteryServiceUuid, BluetoothCacheMode.Cached);
                        var service = serviceResult.Services.FirstOrDefault();
                        if (service == null)
                        {
                            ble.Dispose();
                            continue;
                        }

                        var charResult = await service.GetCharacteristicsForUuidAsync(BatteryLevelCharUuid, BluetoothCacheMode.Cached);
                        var characteristic = charResult.Characteristics.FirstOrDefault();
                        if (characteristic == null)
                        {
                            service.Dispose();
                            ble.Dispose();
                            continue;
                        }

                        var tracked = new TrackedBleGamepad
                        {
                            Device = ble,
                            Characteristic = characteristic
                        };

                        if (_devices.TryAdd(info.Id, tracked))
                        {
                            ble.ConnectionStatusChanged += (_, _) =>
                            {
                                if (ble.ConnectionStatus == BluetoothConnectionStatus.Disconnected &&
                                    _devices.TryRemove(info.Id, out var removed))
                                {
                                    removed.Dispose();
                                }
                            };
                        }
                        else
                        {
                            tracked.Dispose();
                        }
                    }
                    catch
                    {
                        // Ignore inaccessible BLE devices.
                    }
                }

                await PollKnownDevicesAsync();
            }
            catch
            {
                // Ignore enumeration errors on systems without Bluetooth LE.
            }
            finally
            {
                _scanLock.Release();
            }
        }

        private async Task PollKnownDevicesAsync()
        {
            foreach (var kvp in _devices)
            {
                if (_disposed) break;
                var tracked = kvp.Value;

                if (tracked.Device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                    continue;

                try
                {
                    var result = await tracked.Characteristic.ReadValueAsync(BluetoothCacheMode.Uncached);
                    if (result.Status == GattCommunicationStatus.Success)
                    {
                        var reader = DataReader.FromBuffer(result.Value);
                        byte percent = reader.ReadByte();
                        tracked.LastPercent = Math.Clamp((int)percent, 0, 100);
                        tracked.UpdatedUtc = DateTime.UtcNow;
                    }
                }
                catch
                {
                    // Ignore transient BLE GATT read failures.
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var item in _devices.Values)
                item.Dispose();
            _devices.Clear();
            _scanLock.Dispose();
        }
    }
}
