namespace BlueBattery;

/// <summary>Akkustand eines gekoppelten Bluetooth-Geräts.</summary>
public sealed record DeviceBattery(
    Guid ContainerId,
    string Name,
    int Level,
    bool IsConnected,
    DateTime? LastSeen = null,
    DeviceKind Kind = DeviceKind.Unknown);

/// <summary>Grobe Geräteart – bestimmt das Symbol in der Übersicht.</summary>
public enum DeviceKind
{
    Unknown,
    Headphones,
    Mouse,
    Keyboard,
    Speaker,
    Phone,
    Gamepad,
}

/// <summary>
/// Liest die Akkustände, die Windows für Bluetooth-Geräte meldet (klassisches Bluetooth über
/// HFP und Bluetooth LE über den Battery Service). Windows legt den Wert in der
/// Geräteeigenschaft DEVPKEY_Bluetooth_Battery am jeweiligen Geräteknoten ab.
/// </summary>
public static class BluetoothBatteryReader
{
    public static Task<IReadOnlyList<DeviceBattery>> ReadAsync() => Task.Run(Read);

    private static IReadOnlyList<DeviceBattery> Read()
    {
        // 1. Alle vorhandenen Geräteknoten, die einen Akkustand melden.
        var nodes = DeviceQuery.GetObjects(DevObjectType.Device,
            DeviceQuery.BluetoothBattery, DeviceQuery.ContainerId, DeviceQuery.Name, DeviceQuery.IsPresent);

        var batteryByContainer = new Dictionary<Guid, (string Name, int Level)>();
        foreach (var node in nodes)
        {
            if (node.Get<int>(DeviceQuery.BluetoothBattery) is not int raw)
                continue;
            if (node.Get<bool>(DeviceQuery.IsPresent) == false)
                continue;
            if (node.Get<Guid>(DeviceQuery.ContainerId) is not Guid container)
                continue;

            int level = Math.Clamp(raw, 0, 100);
            // Meldet ein Gerät über mehrere Knoten, zählt der niedrigste Wert.
            if (!batteryByContainer.TryGetValue(container, out var existing) || level < existing.Level)
                batteryByContainer[container] = (node.GetString(DeviceQuery.Name) ?? "Unbekanntes Gerät", level);
        }

        if (batteryByContainer.Count == 0)
            return [];

        // 2. Gerätecontainer für Anzeigename ("Flow Headset" statt "... Hands-Free AG") und
        //    Verbindungsstatus. Bewusst keine AssociationEndpoint-Abfrage: die stößt eine
        //    Bluetooth-Suche an und dauert ~30 s.
        var containers = DeviceQuery.GetObjects(DevObjectType.DeviceContainer,
            DeviceQuery.Name, DeviceQuery.ContainerIsConnected, DeviceQuery.ContainerCategory);

        var containerInfo = new Dictionary<Guid, (string? Name, bool Connected, string[] Categories)>();
        foreach (var c in containers)
        {
            if (!Guid.TryParse(c.Id, out var id))
                continue;
            containerInfo[id] = (
                c.GetString(DeviceQuery.Name),
                c.Get<bool>(DeviceQuery.ContainerIsConnected) ?? false,
                c.Properties.TryGetValue(DeviceQuery.ContainerCategory, out var cat) && cat is string[] list ? list : []);
        }

        // 3. Zusammenführen.
        var result = new List<DeviceBattery>();
        foreach (var (container, battery) in batteryByContainer)
        {
            if (containerInfo.TryGetValue(container, out var info))
            {
                string name = string.IsNullOrWhiteSpace(info.Name) ? battery.Name : info.Name;
                var kind = KindFrom(info.Categories, battery.Name, name);
                result.Add(new DeviceBattery(container, name, battery.Level, info.Connected, Kind: kind));
            }
            else
            {
                // Kein passender Container gefunden: Gerät trotzdem anzeigen.
                var kind = KindFrom([], battery.Name);
                result.Add(new DeviceBattery(container, battery.Name, battery.Level, IsConnected: true, Kind: kind));
            }
        }

        return result
            .OrderByDescending(d => d.IsConnected)
            .ThenBy(d => d.Level)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Geräteart aus der Windows-Kategorie (z. B. "Input.Mouse", "Audio.Headphone"); die erste
    /// Kategorie ist die Hauptkategorie. Ohne Kategorie wird der Name herangezogen.
    /// </summary>
    private static DeviceKind KindFrom(string[] categories, params string[] names)
    {
        foreach (var c in categories)
        {
            if (Has(c, "Headphone", "Headset")) return DeviceKind.Headphones;
            if (Has(c, "Mouse")) return DeviceKind.Mouse;
            if (Has(c, "Keyboard")) return DeviceKind.Keyboard;
            if (Has(c, "Speaker")) return DeviceKind.Speaker;
            if (Has(c, "Phone")) return DeviceKind.Phone;
            if (Has(c, "Gaming", "Gamepad", "Joystick")) return DeviceKind.Gamepad;
        }

        foreach (var n in names)
        {
            if (Has(n, "Hands-Free", "Headset", "Headphone", "Kopfhörer", "Buds", "Pods")) return DeviceKind.Headphones;
            if (Has(n, "Mouse", "Maus", "MX Master", "MX Anywhere")) return DeviceKind.Mouse;
            if (Has(n, "Keyboard", "Tastatur")) return DeviceKind.Keyboard;
            if (Has(n, "Speaker", "Lautsprecher")) return DeviceKind.Speaker;
            if (Has(n, "Controller", "Gamepad")) return DeviceKind.Gamepad;
        }

        return DeviceKind.Unknown;

        static bool Has(string text, params string[] parts) =>
            parts.Any(p => text.Contains(p, StringComparison.OrdinalIgnoreCase));
    }
}
