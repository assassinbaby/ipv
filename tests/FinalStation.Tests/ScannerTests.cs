using FinalStation.Application;
using FinalStation.Infrastructure;

namespace FinalStation.Tests;

public class ScanLineBufferTests
{
    [Theory]
    [InlineData("PN-1001\r\n")]
    [InlineData("PN-1001\n")]
    [InlineData("PN-1001\r")]
    public void Every_terminator_style_ends_a_scan(string text) =>
        Assert.Equal(new[] { "PN-1001" }, new ScanLineBuffer().Append(text));

    [Fact]
    public void A_scan_split_over_several_packets_is_joined()
    {
        var buffer = new ScanLineBuffer();

        Assert.Empty(buffer.Append("PN-10"));
        Assert.Empty(buffer.Append("01"));
        Assert.Equal(new[] { "PN-1001" }, buffer.Append("\r\n"));
    }

    [Fact]
    public void Several_scans_in_one_packet_are_separated_and_empty_lines_dropped() =>
        Assert.Equal(new[] { "PN-1001", "PN-9001" }, new ScanLineBuffer().Append("PN-1001\r\n\r\n  PN-9001 \r\nPN-5"));

    [Fact]
    public void Clear_forgets_a_half_received_scan()
    {
        var buffer = new ScanLineBuffer();
        buffer.Append("PN-10");
        buffer.Clear();

        Assert.Equal(new[] { "X" }, buffer.Append("X\n"));
    }

    [Fact]
    public void Endless_noise_without_terminator_is_discarded()
    {
        var buffer = new ScanLineBuffer();

        Assert.Empty(buffer.Append(new string('A', 10_000)));
        Assert.Equal(new[] { "PN-1" }, buffer.Append("\nPN-1\n"));
    }
}

public class ScanStreamReaderTests
{
    [Fact]
    public async Task Reads_scans_from_a_stream_and_keeps_multibyte_characters_together()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("PN-1001\r\nÄB-2\r\n");
        using var stream = new MemoryStream(bytes);
        var scans = new List<string>();

        await ScanStreamReader.ReadAsync(stream, scans.Add, CancellationToken.None);

        Assert.Equal(new[] { "PN-1001", "ÄB-2" }, scans);
    }

    [Fact]
    public async Task Double_reads_are_not_filtered_here()
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("A\nA\n"));
        var scans = new List<string>();

        await ScanStreamReader.ReadAsync(stream, scans.Add, CancellationToken.None);

        Assert.Equal(2, scans.Count); // DuplicateScanFilter does that, once, for all scanner types
    }
}

public class ScannerSettingsTests
{
    private static IReadOnlyList<string> Check(AppSettings s) => SettingsValidator.Validate(SettingsValidator.Normalize(s));

    [Fact]
    public void Defaults_are_valid_and_the_scanner_is_off() =>
        Assert.False(new AppSettings().Scanner.Enabled);

    [Fact]
    public void A_scanner_that_is_on_needs_a_com_port()
    {
        Assert.NotEmpty(Check(new AppSettings { Scanner = new ScannerSettings { Enabled = true, ComPort = " " } }));
        Assert.Empty(Check(new AppSettings { Scanner = new ScannerSettings { Enabled = true, ComPort = "COM33" } }));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(2_000_000)]
    public void Bad_baud_rates_are_refused(int baud) =>
        Assert.NotEmpty(Check(new AppSettings { Scanner = new ScannerSettings { BaudRate = baud } }));

    [Fact]
    public void Copy_interval_and_source_are_checked()
    {
        Assert.NotEmpty(Check(new AppSettings { DataCopy = new DataCopySettings { IntervalSeconds = 5 } }));
        Assert.NotEmpty(Check(new AppSettings { DataCopy = new DataCopySettings { Enabled = true, SourceFolder = " " } }));
        Assert.NotEmpty(Check(new AppSettings { DataCopy = new DataCopySettings { ProcessFolder = "..\\x" } }));
        Assert.Empty(Check(new AppSettings { DataCopy = new DataCopySettings { Enabled = true, SourceFolder = @"\\server\share" } }));
    }

    [Fact]
    public void Scanner_and_copy_settings_survive_save_and_load()
    {
        var path = Path.Combine(Path.GetTempPath(), "fs-set-" + Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            var store = new JsonSettingsStore(path);
            var settings = new AppSettings
            {
                Scanner = new ScannerSettings { Enabled = true, ComPort = "COM33", BaudRate = 9600, Parity = SerialParity.Even },
                DataCopy = new DataCopySettings { Enabled = true, SourceFolder = @"\\s\d", ProcessFolder = "", IntervalSeconds = 30 },
            };
            store.Save(settings);

            var loaded = store.Load().Settings;

            Assert.Equal(settings.Scanner, loaded.Scanner);
            Assert.Equal(settings.DataCopy, loaded.DataCopy);
            Assert.Contains("Even", File.ReadAllText(path)); // written as a word, easy to read
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void An_old_settings_file_without_scanner_sections_gets_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), "fs-set-" + Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ \"SearchDays\": 10 }");

            var loaded = new JsonSettingsStore(path).Load().Settings;

            Assert.Equal(10, loaded.SearchDays);
            Assert.False(loaded.Scanner.Enabled);
            Assert.Equal(115200, loaded.Scanner.BaudRate);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch { /* temp */ }
        }
    }
}

public class SerialScannerServiceTests
{
    private sealed class FakePorts : ISerialPortCatalog
    {
        public string[] Names { get; set; } = Array.Empty<string>();

        public IReadOnlyList<string> GetPortNames() => Names;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the scanner state.");
            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task Switched_off_scanner_is_disabled()
    {
        using var service = new SerialScannerService(new SettingsService(new InMemorySettingsStore()), new FakePorts());

        service.Start();

        await WaitAsync(() => service.State == ScannerState.Disabled && service.Detail.Contains("off"));
    }

    [Fact]
    public async Task A_missing_port_is_reported_and_switching_off_stops_the_retries()
    {
        var settings = new SettingsService(new InMemorySettingsStore
        {
            Stored = new AppSettings { Scanner = new ScannerSettings { Enabled = true, ComPort = "COM77" } }
        });
        using var service = new SerialScannerService(settings, new FakePorts());

        service.Start();
        await WaitAsync(() => service.State == ScannerState.Disconnected);
        Assert.Contains("COM77", service.Detail);

        settings.Update(new AppSettings { Scanner = new ScannerSettings { Enabled = false, ComPort = "COM77" } });
        await WaitAsync(() => service.State == ScannerState.Disabled);
    }

    [Fact]
    public async Task Changes_that_do_not_touch_the_scanner_do_not_restart_it()
    {
        var settings = new SettingsService(new InMemorySettingsStore
        {
            Stored = new AppSettings { Scanner = new ScannerSettings { Enabled = true, ComPort = "COM77" } }
        });
        using var service = new SerialScannerService(settings, new FakePorts());
        var changes = 0;
        service.StateChanged += (_, _) => Interlocked.Increment(ref changes);

        service.Start();
        await WaitAsync(() => service.State == ScannerState.Disconnected);
        await Task.Delay(300); // let the start-up notices finish
        var before = Volatile.Read(ref changes);

        settings.Update(new AppSettings { SearchDays = 10, Scanner = settings.Current.Scanner });
        await Task.Delay(300);

        Assert.Equal(before, Volatile.Read(ref changes));
    }
}