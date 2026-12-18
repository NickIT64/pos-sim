using POS.Shared;

namespace POS.Tests;

public class PosDatabaseTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly PosDatabase _db;

    public PosDatabaseTests()
    {
        _db = new PosDatabase(_folder.File("posdata.db"));
        _db.Initialize();
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Default_cashier_logs_in_with_0000()
    {
        var cashier = await _db.LoginCashierAsync("0000");
        Assert.NotNull(cashier);
        Assert.Null(await _db.LoginCashierAsync("9999"));
    }

    [Fact]
    public async Task Business_day_is_reused_not_reopened_every_launch()
    {
        int first = await _db.GetOrOpenBusinessDayAsync();
        int second = await _db.GetOrOpenBusinessDayAsync();
        Assert.Equal(first, second);

        await _db.CloseBusinessDayAsync(first);
        int third = await _db.GetOrOpenBusinessDayAsync();
        Assert.NotEqual(first, third);
    }

    [Fact]
    public async Task Approved_sale_with_items_is_saved()
    {
        // This used to throw every time: last_insert_rowid was read inside a transaction
        // on a command that wasn't enlisted in it.
        int shift = await StartShiftAsync();
        var items = new[]
        {
            new TransactionLineItem("000001", "Snickers Bar", 1.49m, 2),
            new TransactionLineItem("000002", "Cola 500ml", 2.19m, 1)
        };

        int id = await _db.RecordSaleAsync(new SaleRecord(shift, 5.17m, "TAP", DbStatus.Approved, items, "TERM-001", 1000001, "00", "123456"));

        Assert.True(id > 0);
        var sales = await _db.GetTransactionsByShiftAsync(shift);
        var sale = Assert.Single(sales);
        Assert.Equal(5.17m, sale.Amount);
        Assert.Equal(DbStatus.Approved, sale.Result);
    }

    [Fact]
    public async Task Declined_sales_are_kept_but_not_counted_in_the_total()
    {
        int shift = await StartShiftAsync();
        var items = new[] { new TransactionLineItem("000003", "Salted Chips", 2.79m, 1) };

        await _db.RecordSaleAsync(new SaleRecord(shift, 2.79m, "TAP", DbStatus.Declined, items, "TERM-001", 1000002, "05", ""));
        await _db.RecordSaleAsync(new SaleRecord(shift, 2.79m, "CASH", DbStatus.Approved, items, "TERM-001", 1000003, "00", "CASH"));

        Assert.Equal(2, (await _db.GetTransactionsByShiftAsync(shift)).Count);
        var summary = await _db.GetShiftSummaryAsync(shift);
        Assert.NotNull(summary);
        Assert.Equal(2.79m, summary!.TotalApproved);
    }

    [Fact]
    public async Task Ending_a_shift_closes_it()
    {
        int shift = await StartShiftAsync();
        await _db.EndShiftAsync(shift);

        var summary = await _db.GetShiftSummaryAsync(shift);
        Assert.NotNull(summary!.EndedAtUtc);
    }

    [Fact]
    public async Task Works_the_same_on_a_bosnian_pc()
    {
        using var cultureScope = new CultureScope("sr-Latn-BA");
        int shift = await StartShiftAsync();
        var items = new[] { new TransactionLineItem("000001", "Snickers Bar", 1.49m, 1) };

        await _db.RecordSaleAsync(new SaleRecord(shift, 1.49m, "TAP", DbStatus.Approved, items));

        Assert.Equal(1.49m, Assert.Single(await _db.GetTransactionsByShiftAsync(shift)).Amount);
        Assert.Contains(await _db.GetProductsAsync(), p => p.Price == 1.49m);
    }

    private async Task<int> StartShiftAsync()
    {
        var cashier = await _db.LoginCashierAsync("0000");
        int day = await _db.GetOrOpenBusinessDayAsync();
        return await _db.StartShiftAsync(cashier!.Id, day);
    }
}
