using System.Net;
using System.Net.Sockets;
using Omega;
using ZP200;

namespace POS.Tests;

/// <summary>Omega talking to a real ZP200 over TCP on a random local port. No mocks.</summary>
public class OmegaEndToEndTests : IAsyncLifetime
{
    private readonly TempFolder _folder = new();
    private readonly Zp200Authorizer _authorizer = new(approvalRate: 100, declineAbove: 5000m, nextRandom: _ => 0);
    private Zp200Server _server = null!;

    public Task InitializeAsync()
    {
        _server = new Zp200Server(_authorizer, IPAddress.Loopback, 0);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _folder.Dispose();
    }

    private OmegaPaymentHost NewOmega(int? port = null, string terminal = "TERM-001") => new(new OmegaOptions
    {
        HostPort = port ?? _server.Port,
        TerminalId = terminal,
        ConnectionTimeoutMs = 3000,
        StateDirectory = _folder.File("state"),
        LogDirectory = _folder.File("logs")
    });

    private static OmegaTransactionRequest Card(decimal amount, string pan = TestCards.Visa) => new()
    {
        Amount = amount,
        CardMethod = "TAP",
        Card = new PaymentCardData { Pan = pan },
        LineItems = new[] { new OmegaLineItem { Plu = "000001", Name = "Snickers Bar", UnitPrice = amount, Quantity = 1 } }
    };

    [Fact]
    public async Task Card_sale_gets_approved_by_the_host()
    {
        var omega = NewOmega();

        var result = await omega.ProcessSaleAsync(Card(4.98m));

        Assert.True(result.Approved);
        Assert.False(result.ApprovedOffline);
        Assert.Equal("00", result.HostResponseCode);
        Assert.Equal("B001", result.BatchId);
        Assert.Equal(0, omega.OpenTransactionCount);
        Assert.Equal(1, omega.CurrentBatch.CardCount);
    }

    [Fact]
    public async Task Amount_survives_a_bosnian_locale_end_to_end()
    {
        using var cultureScope = new CultureScope("sr-Latn-BA");
        var omega = NewOmega();

        await omega.ProcessSaleAsync(Card(1.49m));
        var close = await omega.CloseBatchAsync();

        // The host saw 1.49, not 149.00.
        Assert.True(close.Closed);
        Assert.Equal(1.49m, close.HostTotal);
    }

    [Fact]
    public async Task Bad_card_is_declined_locally_and_never_reaches_the_host()
    {
        var omega = NewOmega();

        var result = await omega.ProcessSaleAsync(Card(4.98m, pan: "4111111111111112"));

        Assert.False(result.Approved);
        Assert.Equal("14", result.HostResponseCode);
        Assert.Equal(0, omega.CurrentBatch.CardCount);
    }

    [Fact]
    public async Task Log_file_never_has_the_full_pan()
    {
        var omega = NewOmega();
        await omega.ProcessSaleAsync(Card(4.98m));

        string log = await File.ReadAllTextAsync(omega.LogPath);
        Assert.DoesNotContain(TestCards.Visa, log);
        Assert.Contains("411111******1111", log);
    }

    [Fact]
    public async Task Host_down_under_floor_limit_approves_offline_then_forwards()
    {
        int deadPort = FreePort();
        var offline = NewOmega(port: deadPort);

        var result = await offline.ProcessSaleAsync(Card(12.50m));

        Assert.True(result.Approved);
        Assert.True(result.ApprovedOffline);
        Assert.Equal("Y3", result.HostResponseCode);
        Assert.Contains("APPROVED OFFLINE", result.ReceiptText);
        Assert.Equal(1, offline.PendingSafCount);

        // Same terminal, host is back. The queue was saved to disk so a fresh instance picks it up.
        var online = NewOmega();
        Assert.Equal(1, online.PendingSafCount);
        Assert.Equal(1, await online.ForwardSafAsync());
        Assert.Equal(0, online.PendingSafCount);

        var close = await online.CloseBatchAsync();
        Assert.True(close.Closed);
        Assert.Equal(12.50m, close.HostTotal);
    }

    [Fact]
    public async Task Host_down_over_floor_limit_declines_with_91()
    {
        var omega = NewOmega(port: FreePort());

        var result = await omega.ProcessSaleAsync(Card(120m));

        Assert.False(result.Approved);
        Assert.Equal("91", result.HostResponseCode);
        Assert.Equal(0, omega.PendingSafCount);
    }

    [Fact]
    public async Task Batch_close_refuses_while_offline_sales_are_stuck()
    {
        var omega = NewOmega(port: FreePort());
        await omega.ProcessSaleAsync(Card(5m));

        var close = await omega.CloseBatchAsync();

        Assert.False(close.Closed);
        Assert.Equal(1, omega.PendingSafCount);
    }

    [Fact]
    public async Task Batch_close_balances_and_moves_to_the_next_batch()
    {
        var omega = NewOmega();
        await omega.ProcessSaleAsync(Card(1.49m));
        await omega.ProcessSaleAsync(Card(2.19m, pan: TestCards.Mastercard));
        await omega.ProcessSaleAsync(new OmegaTransactionRequest { Amount = 2.79m, CashTendered = 5m, TransactionType = "CASH" });

        var close = await omega.CloseBatchAsync();

        Assert.True(close.Closed);
        Assert.True(close.InBalance);
        Assert.Equal(2, close.CardCount);
        Assert.Equal(3.68m, close.CardTotal);
        Assert.Equal(1, close.CashCount);
        Assert.Equal("B002", close.NextBatchId);
        Assert.Equal(0, omega.CurrentBatch.CardCount);
    }

    [Fact]
    public async Task Stan_keeps_counting_after_a_restart()
    {
        // If the STAN reset to 1 on every launch, the host would call the first sale after a restart a duplicate.
        var first = NewOmega();
        var a = await first.ProcessSaleAsync(Card(1m));

        var second = NewOmega();
        var b = await second.ProcessSaleAsync(Card(1m));

        Assert.Equal(a.Stan + 1, b.Stan);
        Assert.True(b.Approved);
    }

    [Fact]
    public async Task Two_lanes_do_not_share_state()
    {
        var lane1 = NewOmega(terminal: "TERM-001");
        var lane2 = NewOmega(terminal: "TERM-002");

        await lane1.ProcessSaleAsync(Card(1m));
        await lane2.ProcessSaleAsync(Card(2m));

        Assert.Equal(1m, lane1.CurrentBatch.CardTotal);
        Assert.Equal(2m, lane2.CurrentBatch.CardTotal);
        Assert.NotEqual(lane1.LogPath, lane2.LogPath);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
