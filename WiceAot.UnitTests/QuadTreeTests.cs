using DirectN;
using Wice.Utilities;
using Xunit;

namespace WiceAot.UnitTests;

public class QuadTreeTests
{
    [Fact]
    public void Insert_SubnormalOrTinyBounds_DoesNotStackOverflow()
    {
        var tree = new QuadTree<string>(new D2D_RECT_F(0, 0, 1000, 1000));
        var tiny = new D2D_RECT_F(10f, 10f, 10f + 1e-6f, 10f + 1e-6f);

        tree.Insert("tiny", tiny);

        var hits = tree.GetIntersectingNodes(new D2D_RECT_F(9, 9, 11, 11)).ToList();
        Assert.Contains("tiny", hits);
    }

    [Fact]
    public void Insert_DuplicateKey_ThrowsWithoutCorruptingTree()
    {
        var tree = new QuadTree<string>(new D2D_RECT_F(0, 0, 1000, 1000));
        var rect1 = new D2D_RECT_F(10, 10, 50, 50);
        var rect2 = new D2D_RECT_F(200, 200, 250, 250);

        tree.Insert("item", rect1);
        Assert.Throws<ArgumentException>(() => tree.Insert("item", rect2));

        // Original item is still intact and removable; no orphaned node at rect2.
        Assert.Empty(tree.GetIntersectingNodes(rect2));
        Assert.True(tree.Remove("item"));
        Assert.Empty(tree.GetIntersectingNodes(rect1));
        Assert.Empty(tree.GetIntersectingNodes(rect2));
    }

    [Fact]
    public async Task ConcurrentQuadTree_InsertDuplicateAndConcurrentDump_IsSafe()
    {
        var tree = new ConcurrentQuadTree<int>(new D2D_RECT_F(0, 0, 2000, 2000));
        tree.Insert(1, new D2D_RECT_F(10, 10, 20, 20));
        Assert.Throws<ArgumentException>(() => tree.Insert(1, new D2D_RECT_F(100, 100, 120, 120)));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var writer = Task.Run(() =>
        {
            var i = 2;
            while (!cts.IsCancellationRequested)
            {
                var x = (i * 17) % 1900;
                var y = (i * 31) % 1900;
                tree.Move(i % 64, new D2D_RECT_F(x, y, x + 25, y + 25));
                if (i % 5 == 0)
                {
                    tree.Remove((i - 3) % 64);
                }
                i++;
            }
        });

        var dumper = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                using var sw = new StringWriter();
                tree.Dump(sw);
                _ = tree.GetIntersectingNodes(new D2D_RECT_F(0, 0, 500, 500)).Count();
            }
        });

        await Task.WhenAll(writer, dumper);
    }
}
