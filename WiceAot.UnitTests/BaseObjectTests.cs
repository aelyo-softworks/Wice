using System.Runtime.CompilerServices;
using Wice;
using Xunit;

namespace WiceAot.UnitTests;

public class BaseObjectTests
{
    private class TestBaseObject : BaseObject
    {
        public static BaseObjectProperty ValueProperty { get; } = BaseObjectProperty.Add<int>(typeof(TestBaseObject), nameof(Value), 42);

        public int Value
        {
            get => (int)GetPropertyValue(ValueProperty)!;
            set => SetPropertyValue(ValueProperty, value);
        }
    }

    private sealed class DerivedTestBaseObject : TestBaseObject
    {
        public static new BaseObjectProperty ValueProperty { get; } = BaseObjectProperty.Add<int>(typeof(DerivedTestBaseObject), nameof(Value), 99);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (int Id, WeakReference<BaseObject> WeakRef) CreateTransientObject()
    {
        var obj = new TestBaseObject { Value = 123 };
        var id = obj.Id;
        var wr = new WeakReference<BaseObject>(obj);
        obj = null;
        return (id, wr);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive(WeakReference<BaseObject> weakRef) => weakRef.TryGetTarget(out _);

    [Fact]
    public void BaseObject_IsNotLeakedByObjectsByIdRegistry()
    {
        var (id, weakRef) = CreateTransientObject();

        for (var i = 0; i < 10 && IsAlive(weakRef); i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }

        Assert.False(IsAlive(weakRef));
        Assert.Null(BaseObject.GetById(id));
    }

    [Fact]
    public void BaseObjectProperty_PreservesDefaultValueAndResolvesMostDerivedByName()
    {
        // Trigger static registration of derived override property
        _ = DerivedTestBaseObject.ValueProperty;

        var baseObj = new TestBaseObject();
        var derivedObj = new DerivedTestBaseObject();

        Assert.Equal(42, baseObj.Value);
        Assert.Equal(99, derivedObj.Value);

        var resolved = BaseObjectProperty.GetByName(nameof(TestBaseObject.Value), typeof(DerivedTestBaseObject));
        Assert.NotNull(resolved);
        Assert.Equal(typeof(DerivedTestBaseObject), resolved!.DeclaringType);
    }
}
