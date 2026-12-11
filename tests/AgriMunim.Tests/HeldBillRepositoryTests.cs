using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class HeldBillRepositoryTests : IDisposable
{
    private readonly TestShop _shop = new();

    public void Dispose() => _shop.Dispose();

    [Fact]
    public void Save_list_get_and_remove_a_held_bill()
    {
        var repository = new HeldBillRepository(_shop.Database);
        var lines = new[]
        {
            new HeldBillLine(4, 2.5m, 25_000, 1_000),
            new HeldBillLine(7, 1m, 12_000, 0)
        };

        var id = repository.Save(null, "Ramesh Patil", lines, 71_500);
        var listed = repository.List();
        var bill = repository.Get(id);

        Assert.Single(listed);
        Assert.NotNull(bill);
        Assert.Equal("Ramesh Patil", bill.CustomerName);
        Assert.Null(bill.CustomerId);
        Assert.Equal(2, bill.LineCount);
        Assert.Equal(71_500, bill.ApproxTotalPaise);
        Assert.Equal(lines, bill.Lines);

        Assert.True(repository.Remove(id));
        Assert.Empty(repository.List());
        Assert.False(repository.Remove(id));
    }

    [Fact]
    public void Held_bills_do_not_create_invoices_or_move_stock()
    {
        var repository = new HeldBillRepository(_shop.Database);
        repository.Save(null, string.Empty, new[] { new HeldBillLine(1, 1m, 100, 0) }, 118);

        Assert.Empty(new BillingRepository(_shop.Database).Recent(10));
    }

    [Fact]
    public void Empty_held_bill_is_rejected()
    {
        var repository = new HeldBillRepository(_shop.Database);
        Assert.Throws<ArgumentException>(() =>
            repository.Save(null, string.Empty, Array.Empty<HeldBillLine>(), 0));
    }
}
