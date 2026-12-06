namespace TypeAccessorLib.Tests;

[TypeAccessible(typeof(GeneratedModel))]
[TypeAccessible(typeof(GeneratedDerived))]
public partial class TestContext
{
}

public sealed class GeneratedModel
{
    public string? Name { get; set; }
    public int Count;
    public int ReadOnly => Count;
    public int InitOnly { get; init; }
    public int WriteOnly { set => Count = value; }
    public byte[] Bytes { get; set; } = [];
    public int this[int index] => index;
}

public class GeneratedAccessorTests
{
    [Fact]
    public void GeneratedAccessorsReadWriteAndExposeTypedDelegates()
    {
        GeneratedTypeAccessor<GeneratedModel> accessor = TestContext.GeneratedModel;
        var model = new GeneratedModel();
        accessor.Set(model, nameof(GeneratedModel.Name), "Ada");
        accessor.GetMember<int>(nameof(GeneratedModel.Count)).SetValue(model, 12);

        Assert.Equal("Ada", accessor.Get(model, nameof(GeneratedModel.Name)));
        Assert.Equal(12, accessor.GetMember<int>(nameof(GeneratedModel.Count)).GetValue(model));
        Assert.Equal(12, accessor.Get(model, nameof(GeneratedModel.ReadOnly)));
        Assert.False(accessor.GetMember(nameof(GeneratedModel.InitOnly)).CanWrite);
        Assert.False(accessor.GetMember(nameof(GeneratedModel.WriteOnly)).CanRead);
        Assert.Throws<InvalidOperationException>(() => accessor.Set(model, nameof(GeneratedModel.InitOnly), 1));
        Assert.Throws<InvalidOperationException>(() => accessor.Set(model, nameof(GeneratedModel.InitOnly), "wrong type"));
        Assert.Throws<KeyNotFoundException>(() => accessor.GetMember("Item"));
        Assert.Throws<ArgumentException>(() => accessor.GetMember<long>(nameof(GeneratedModel.Count)));
    }

    [Fact]
    public void GeneratedAccessorsIncludeInheritedMembersAndOverrides()
    {
        var model = new GeneratedDerived();
        GeneratedTypeAccessor<GeneratedDerived> accessor = TestContext.GeneratedDerived;
        accessor.Set(model, nameof(GeneratedBase.Number), 4);
        Assert.Equal(4, model.Number);
        Assert.Equal("derived", accessor.Get<string>(model, nameof(GeneratedBase.Name)));
    }
}

public class GeneratedBase
{
    public int Number { get; set; }
    public virtual string Name => "base";
}

public sealed class GeneratedDerived : GeneratedBase
{
    public override string Name => "derived";
}
