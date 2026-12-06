namespace TypeAccessorLib.Tests;

public class TypeAccessorTests
{
    [Fact]
    public void ReadsAndWritesPropertiesAndFields()
    {
        TypeAccessor<Model> accessor = TypeAccessor.Create<Model>();
        var model = new Model();

        accessor.Set(model, nameof(Model.Name), "Ada");
        accessor.Set(model, nameof(Model.Count), 42);
        accessor.Set(model, nameof(Model.Optional), 7);

        Assert.Equal("Ada", accessor.Get<string>(model, nameof(Model.Name)));
        Assert.Equal(42, accessor.Get(model, nameof(Model.Count)));
        Assert.Equal(7, accessor.Get<int?>(model, nameof(Model.Optional)));
        Assert.Equal(42, model.Count);
        accessor.Set(model, nameof(Model.Optional), null);
        Assert.Null(accessor.Get<int?>(model, nameof(Model.Optional)));

        MemberAccessor<Model, int> count = accessor.GetMember<int>(nameof(Model.Count));
        count.Set(model, 43);
        Assert.Equal(43, count.Get(model));
        Assert.Same(count, accessor.GetMember<int>(nameof(Model.Count)));
        Assert.Same(accessor, TypeAccessor.Create<Model>());
    }

    [Fact]
    public void ReportsMemberCapabilitiesAndProtectsNonPublicAndInitOnlyAccessors()
    {
        TypeAccessor<Model> accessor = TypeAccessor.Create<Model>();
        var model = new Model();

        Assert.True(accessor.GetMember(nameof(Model.ReadOnly)).CanRead);
        Assert.False(accessor.GetMember(nameof(Model.ReadOnly)).CanWrite);
        Assert.False(accessor.GetMember(nameof(Model.WriteOnly)).CanRead);
        Assert.True(accessor.GetMember(nameof(Model.WriteOnly)).CanWrite);
        Assert.False(accessor.GetMember(nameof(Model.InitOnly)).CanWrite);
        Assert.False(accessor.GetMember(nameof(Model.ReadOnlyField)).CanWrite);
        Assert.Throws<InvalidOperationException>(() => accessor.Set(model, nameof(Model.ReadOnly), 1));
        Assert.Throws<InvalidOperationException>(() => accessor.Get(model, nameof(Model.WriteOnly)));
        Assert.Throws<InvalidOperationException>(() => accessor.GetMember<int>(nameof(Model.InitOnly)).Set(model, 1));
        Assert.Throws<InvalidOperationException>(() => accessor.Set(model, nameof(Model.ReadOnlyField), 1));
        accessor.Set(model, nameof(Model.WriteOnly), 12);
        Assert.Equal(12, model.ReadOnly);
    }

    [Fact]
    public void RejectsMissingNamesWrongTypesAndNullInstances()
    {
        TypeAccessor<Model> accessor = TypeAccessor.Create<Model>();
        var model = new Model();

        Assert.Throws<KeyNotFoundException>(() => accessor.GetMember("name"));
        Assert.Throws<KeyNotFoundException>(() => accessor.GetMember("Item"));
        Assert.Throws<KeyNotFoundException>(() => accessor.GetMember(nameof(Model.Static)));
        Assert.Throws<ArgumentNullException>(() => accessor.GetMember(null!));
        Assert.Throws<ArgumentException>(() => accessor.GetMember<object>(nameof(Model.Name)));
        Assert.Throws<InvalidCastException>(() => accessor.Set(model, nameof(Model.Count), "wrong"));
        Assert.Throws<ArgumentNullException>(() => accessor.Get(null!, nameof(Model.Count)));
        Assert.Throws<ArgumentNullException>(() => accessor.GetMember<int>(nameof(Model.Count)).Set(null!, 1));
    }

    [Fact]
    public void SupportsInheritedMembersAndVirtualDispatch()
    {
        TypeAccessor<Derived> accessor = TypeAccessor.Create<Derived>();
        var model = new Derived();

        accessor.Set(model, nameof(Base.Number), 3);
        Assert.Equal(3, model.Number);
        Assert.Equal("derived", accessor.Get<string>(model, nameof(Base.Text)));
    }

    [Fact]
    public void SupportsInheritedInterfaceMembers()
    {
        TypeAccessor<IChild> accessor = TypeAccessor.Create<IChild>();
        IChild model = new InterfaceModel();

        accessor.GetMember<int>(nameof(IParent.Value)).Set(model, 5);
        Assert.Equal(5, accessor.Get<int>(model, nameof(IParent.Value)));
    }

    [Fact]
    public void InvokesGettersOncePerRead()
    {
        TypeAccessor<CountingModel> accessor = TypeAccessor.Create<CountingModel>();
        var model = new CountingModel();

        Assert.Equal(1, accessor.Get<int>(model, nameof(CountingModel.Value)));
        Assert.Equal(2, accessor.Get(model, nameof(CountingModel.Value)));
    }

    [Fact]
    public void RejectsAmbiguousNamesRatherThanChoosingAnArbitraryMember()
    {
        Assert.Throws<InvalidOperationException>(() => TypeAccessor.Create<Ambiguous>());
    }

    [Fact]
    public void ConcurrentUseSharesAccessorsAndReadsCurrentValues()
    {
        TypeAccessor<Model> accessor = TypeAccessor.Create<Model>();
        MemberAccessor<Model, int> expected = accessor.GetMember<int>(nameof(Model.Count));

        Parallel.For(0, 1000, i =>
        {
            MemberAccessor<Model, int> member = accessor.GetMember<int>(nameof(Model.Count));
            var model = new Model();
            member.Set(model, i);
            Assert.Same(expected, member);
            Assert.Equal(i, member.Get(model));
        });
    }

    public class Model
    {
        public string Name { get; set; } = "";
        public int Count;
        public int? Optional { get; set; }
        public int ReadOnly { get; private set; }
        public int WriteOnly { private get => ReadOnly; set => ReadOnly = value; }
        public int InitOnly { get; init; }
        public readonly int ReadOnlyField;
        public static int Static { get; set; }
        public int this[int index] => index;
    }

    public class Base
    {
        public int Number { get; set; }
        public virtual string Text => "base";
    }

    public sealed class Derived : Base
    {
        public override string Text => "derived";
    }

    public class AmbiguousBase
    {
        public int Value;
    }

    public sealed class Ambiguous : AmbiguousBase
    {
        public new string Value { get; set; } = "";
    }

    public interface IParent
    {
        int Value { get; set; }
    }

    public interface IChild : IParent
    {
    }

    public sealed class InterfaceModel : IChild
    {
        public int Value { get; set; }
    }

    public sealed class CountingModel
    {
        private int _count;

        public int Value => ++_count;
    }
}
