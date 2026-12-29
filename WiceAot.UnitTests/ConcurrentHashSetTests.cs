using Wice.Utilities;
using Xunit;

namespace WiceAot.UnitTests;

public class ConcurrentHashSetTests
{
    [Fact]
    public void Clear_AndConcurrentMutations_MaintainConsistency()
    {
        var set = new ConcurrentHashSet<int>();
        for (var i = 0; i < 5000; i++)
        {
            Assert.True(set.Add(i));
        }

        Assert.Equal(5000, set.Count);
        set.Clear();
        Assert.True(set.IsEmpty);
        Assert.Empty(set);

        Parallel.For(0, 8, worker =>
        {
            var start = worker * 500;
            for (var i = start; i < start + 500; i++)
            {
                Assert.True(set.Add(i));
                Assert.Contains(i, set);
            }
        });

        Assert.Equal(4000, set.Count);

        Parallel.For(0, 8, worker =>
        {
            var start = worker * 500;
            for (var i = start; i < start + 250; i++)
            {
                Assert.True(set.TryRemove(i));
            }
        });

        Assert.Equal(2000, set.Count);
    }
}
