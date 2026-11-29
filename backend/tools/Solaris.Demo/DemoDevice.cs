using System.Globalization;
using Solaris.Simulation;

namespace Solaris.Demo;

/// <summary>
/// One demo installation's device: its key and what its readings are made from. Its readings run from
/// <see cref="ActivatedAt"/> to <see cref="SilentSince"/>, or on for as long as the simulator runs. <see cref="Silent"/>
/// marks the one Active system that stopped reporting on purpose, so the fleet's view has an Offline one to show.
/// </summary>
public sealed record DemoDevice(
    int InstallationId,
    string DeviceKey,
    decimal SystemSizeKw,
    string State,
    string TimeZone,
    SystemCondition Condition,
    DateTime ActivatedAt,
    DateTime? SilentSince,
    bool Silent = false)
{
    private const string Header = "installation_id,device_key,system_size_kw,state,time_zone,condition,activated_at,silent_since";

    /// <summary>
    /// Writes the devices to <paramref name="path"/> through a file beside it, readable by its owner only, so a
    /// reader never sees half a file. Returns the temporary file: <see cref="Publish"/> puts it in place.
    /// </summary>
    public static async Task<string> WriteDraftAsync(IReadOnlyList<DemoDevice> devices, string path)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var draft = full + ".draft";
        var lines = new List<string> { Header };
        lines.AddRange(devices.Select(d => string.Join(',',
            d.InstallationId.ToString(CultureInfo.InvariantCulture), d.DeviceKey,
            d.SystemSizeKw.ToString(CultureInfo.InvariantCulture), d.State, d.TimeZone, d.Condition,
            d.ActivatedAt.ToString("O", CultureInfo.InvariantCulture),
            d.SilentSince?.ToString("O", CultureInfo.InvariantCulture) ?? "")));
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        // A draft left by a failed run may be readable by others: start from a new file
        File.Delete(draft);
        await using (var stream = new FileStream(draft, options))
        await using (var writer = new StreamWriter(stream))
        {
            foreach (var line in lines)
                await writer.WriteLineAsync(line);
        }
        return draft;
    }

    public static void Publish(string draft, string path) => File.Move(draft, Path.GetFullPath(path), overwrite: true);

    public static async Task<IReadOnlyList<DemoDevice>> ReadAsync(string path)
    {
        var lines = await File.ReadAllLinesAsync(path);
        if (lines.Length == 0 || lines[0] != Header)
            throw new InvalidDataException($"{path} isn't a devices file: its first line must be {Header}.");
        return lines.Skip(1).Where(l => l.Length > 0).Select(line =>
        {
            var f = line.Split(',');
            // The file holds only the systems still Active, so one with a time it went silent is silent on purpose
            return new DemoDevice(int.Parse(f[0], CultureInfo.InvariantCulture), f[1],
                decimal.Parse(f[2], CultureInfo.InvariantCulture), f[3], f[4], Enum.Parse<SystemCondition>(f[5]),
                DateTime.Parse(f[6], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                f[7].Length == 0 ? null : DateTime.Parse(f[7], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                Silent: f[7].Length > 0);
        }).ToList();
    }
}
