using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using FastAccessor = FastMember.TypeAccessor;
using RuntimeAccessor = TypeAccessorLib.RuntimeTypeAccessor;

[MemoryDiagnoser]
[CategoriesColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class RuntimeNameBenchmarks
{
    private const int Count = 32;
    private object _row = null!;
    private FastAccessor _fast = null!;
    private RuntimeAccessor _ours = null!;
    private readonly string[] _names = new string[Count];
    private readonly object?[] _values = new object?[Count];
    private readonly object?[] _results = new object?[Count];

    public enum Shape { Single, Order, Invoice }
    [Params(Shape.Single, Shape.Order, Shape.Invoice)]
    public Shape Model { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _row = Model switch
        {
            Shape.Single => new Counter(),
            Shape.Order => new OrderRow(),
            _ => new InvoiceExport()
        };
        _fast = FastAccessor.Create(_row.GetType());
        _ours = TypeAccessorLib.TypeAccessor.Create(_row.GetType());
        (string Name, object Value)[] samples = Model == Shape.Single
            ? [(nameof(Counter.Number), 42)]
            : [(nameof(OrderRow.OrderId), 123456789L), (nameof(OrderRow.Discount), 0.125m),
               (nameof(OrderRow.Customer), new Customer("Ada")), (nameof(OrderRow.Revision), 42),
               (nameof(OrderRow.Currency), "USD"), (nameof(OrderRow.OrderDate), new DateTime(2026, 1, 1)),
               (nameof(OrderRow.Complete), true), (nameof(OrderRow.OrderNo), "AB-123")];
        if (Model == Shape.Invoice)
        {
            // Mix core order data with similar billing and shipping column names.
            samples = [.. samples,
                (nameof(InvoiceExport.BillingAddress1), "Box 13"), (nameof(InvoiceExport.ShippingAddress1), "Park St"),
                (nameof(InvoiceExport.BillingPostalCode), "12345"), (nameof(InvoiceExport.ShippingPostalCode), "54321"),
                (nameof(InvoiceExport.BillingCity), "Oslo"), (nameof(InvoiceExport.ShippingCity), "Lund"),
                (nameof(InvoiceExport.BillingCountry), "NO"), (nameof(InvoiceExport.ShippingCountry), "SE")];
        }
        var random = new Random(1729);
        var order = Enumerable.Range(0, Count).Select(i => i % samples.Length).ToArray();
        random.Shuffle(order);
        for (int i = 0; i < Count; i++)
        {
            var sample = samples[order[i]];
            _names[i] = new string(sample.Name.AsSpan());
            _values[i] = sample.Value;
            _ours.Set(_row, _names[i], sample.Value);
            if (!Equals(_fast[_row, _names[i]], sample.Value)) throw new InvalidOperationException();
            _row = Activator.CreateInstance(_row.GetType())!;
            _fast[_row, _names[i]] = sample.Value;
            if (!Equals(_ours.Get(_row, _names[i]), sample.Value)) throw new InvalidOperationException();
            _row = Activator.CreateInstance(_row.GetType())!;
        }
        FastWrite();
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Count), BenchmarkCategory("Read")]
    public void FastRead()
    {
        for (int i = 0; i < Count; i++) _results[i] = _fast[_row, _names[i]];
    }

    [Benchmark(OperationsPerInvoke = Count), BenchmarkCategory("Read")]
    public void RuntimeRead()
    {
        for (int i = 0; i < Count; i++) _results[i] = _ours.Get(_row, _names[i]);
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Count), BenchmarkCategory("Write")]
    public void FastWrite()
    {
        for (int i = 0; i < Count; i++) _fast[_row, _names[i]] = _values[i];
    }

    [Benchmark(OperationsPerInvoke = Count), BenchmarkCategory("Write")]
    public void RuntimeWrite()
    {
        for (int i = 0; i < Count; i++) _ours.Set(_row, _names[i], _values[i]);
    }

    public sealed class Counter { public int Number { get; set; } }
    public sealed record Customer(string Name);
    public class Entity
    {
        public long OrderId { get; set; }
        public virtual int Revision { get; set; }
    }

    public class OrderRow : Entity
    {
        public override int Revision { get; set; }
        public decimal? Discount { get; set; }
        public Customer? Customer { get; set; }
        public string? Currency;
        public DateTime OrderDate { get; set; }
        public bool Complete { get; set; }
        public string? OrderNo { get; set; }
    }
    public sealed class InvoiceExport : OrderRow
    {
        public string? BillingAddress1 { get; set; }
        public string? BillingAddress2 { get; set; }
        public string? BillingAddress3 { get; set; }
        public string? BillingPostalCode { get; set; }
        public string? BillingCity { get; set; }
        public string? BillingRegion { get; set; }
        public string? BillingCountry { get; set; }
        public string? BillingContact { get; set; }
        public string? BillingCompany { get; set; }
        public string? BillingPhone { get; set; }
        public string? BillingEmail { get; set; }
        public string? BillingAccount { get; set; }
        public string? BillingInstructions { get; set; }
        public string? ShippingAddress1 { get; set; }
        public string? ShippingAddress2 { get; set; }
        public string? ShippingAddress3 { get; set; }
        public string? ShippingPostalCode { get; set; }
        public string? ShippingCity { get; set; }
        public string? ShippingRegion { get; set; }
        public string? ShippingCountry { get; set; }
        public string? ShippingContact { get; set; }
        public string? ShippingCompany { get; set; }
        public string? ShippingPhone { get; set; }
        public string? ShippingEmail { get; set; }
        public string? ShippingAccount { get; set; }
        public string? ShippingInstructions { get; set; }
    }
}
