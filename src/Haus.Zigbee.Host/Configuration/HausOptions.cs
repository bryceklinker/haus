using System;
using Haus.Mqtt.Client.Settings;
using Haus.Zigbee.Host.Zigbee.Resolvers;

namespace Haus.Zigbee.Host.Configuration;

public class HausOptions : HausMqttSettings
{
    public DeviceTypeOptions[] DeviceTypeOptions { get; set; } = [];
}
