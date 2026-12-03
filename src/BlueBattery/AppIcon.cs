namespace BlueBattery;

/// <summary>Das App-Icon (Assets\BlueBattery.ico), als Ressource eingebettet.</summary>
internal static class AppIcon
{
    /// <summary>Das Icon mit allen enthaltenen Größen – z. B. für Fenster.</summary>
    public static Icon Load()
    {
        using var stream = Open();
        return new Icon(stream);
    }

    /// <summary>Die Variante, die am besten zur gewünschten Pixelgröße passt.</summary>
    public static Icon Load(int size)
    {
        using var stream = Open();
        return new Icon(stream, size, size);
    }

    private static Stream Open() =>
        typeof(AppIcon).Assembly.GetManifestResourceStream("BlueBattery.ico")
        ?? throw new InvalidOperationException("Eingebettetes App-Icon fehlt.");
}
