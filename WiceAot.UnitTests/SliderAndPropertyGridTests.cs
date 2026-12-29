using System.ComponentModel;
using Wice;
using Wice.PropertyGrid;
using Xunit;

namespace WiceAot.UnitTests;

public class SliderAndPropertyGridTests
{
    [Fact]
    public void Slider_AllBuiltInNumericTypes_InitializeWithoutInvalidCastException()
    {
        Assert.Equal((byte)100, new Slider<byte>().MaxValue);
        Assert.Equal((sbyte)100, new Slider<sbyte>().MaxValue);
        Assert.Equal((short)100, new Slider<short>().MaxValue);
        Assert.Equal((ushort)100, new Slider<ushort>().MaxValue);
        Assert.Equal(100, new Slider<int>().MaxValue);
        Assert.Equal(100u, new Slider<uint>().MaxValue);
        Assert.Equal(100L, new Slider<long>().MaxValue);
        Assert.Equal(100UL, new Slider<ulong>().MaxValue);
        Assert.Equal(1f, new Slider<float>().MaxValue);
        Assert.Equal(1d, new Slider<double>().MaxValue);
        Assert.Equal(1m, new Slider<decimal>().MaxValue);
    }

    public enum SampleEnum
    {
        First,
        Second,
    }

    public sealed class SampleModel
    {
        private readonly string[] _items = ["a", "b"];
        private string _writeOnly = string.Empty;

        public string Name { get; set; } = "hello";
        public int Count { get; set; } = 7;
        public int? NullableCount { get; set; } = 5;

        [TypeConverter(typeof(EnumConverter))]
        public SampleEnum Mode { get; set; } = SampleEnum.First;

        // Indexer should be skipped cleanly without TargetParameterCountException
        public string this[int index]
        {
            get => _items[index];
            set => _items[index] = value;
        }

        // Write-only property should be skipped cleanly
        public string WriteOnly
        {
            set => _writeOnly = value;
        }

        public string ReadBackWriteOnly() => _writeOnly;
    }

    [Fact]
    public void PropertyGridSource_SkipsIndexersAndWriteOnly_HandlesEnumConverterAndOperatorPrecedence()
    {
        var grid = new PropertyGrid<SampleModel>();
        var model = new SampleModel();
        var source = new PropertyGridSource<SampleModel>(grid, model);
        source.AddProperties();

        Assert.DoesNotContain(source.Properties, p => p.Name == "Item");
        Assert.DoesNotContain(source.Properties, p => p.Name == nameof(SampleModel.WriteOnly));

        var modeProp = source.GetProperty(nameof(SampleModel.Mode));
        Assert.NotNull(modeProp);
        Assert.Equal(SampleEnum.First, modeProp!.Value);

        // Non-nullable string set to empty string must remain "" (not coerced to null)
        var nameProp = source.GetProperty(nameof(SampleModel.Name))!;
        nameProp.Value = string.Empty;
        Assert.True(nameProp.TryGetTargetValue(out var nameTarget));
        Assert.Equal(string.Empty, nameTarget);

        // Non-nullable int set to whitespace must NOT silently return true with value == null
        var countProp = source.GetProperty(nameof(SampleModel.Count))!;
        countProp.Value = "   ";
        Assert.False(countProp.TryGetTargetValue(out _));

        // Nullable int set to whitespace MUST convert to null
        var nullableProp = source.GetProperty(nameof(SampleModel.NullableCount))!;
        nullableProp.Value = "   ";
        Assert.True(nullableProp.TryGetTargetValue(out var nullableTarget));
        Assert.Null(nullableTarget);
    }
}
