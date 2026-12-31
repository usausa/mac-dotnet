namespace MacDotNet.SystemInfo;

using System.Buffers.Binary;

public sealed class CpuFrequencyTests
{
    [Theory]
    [InlineData(new uint[] { 600_000_000, 972_000_000, 2_064_000_000 }, 600, 2064)]
    [InlineData(new uint[] { 600_000_000, 828_000_000, 3_204_000_000 }, 600, 3204)]
    [InlineData(new uint[] { 1_020_000, 1_404_000, 2_892_000 }, 1020, 2892)]
    [InlineData(new uint[] { 1_440_000, 2_004_000, 4_788_000 }, 1440, 4788)]
    public void FrequencyTableIsMegahertzRegardlessOfRawUnit(uint[] raw, int first, int last)
    {
        // Arrange
        var bytes = new byte[raw.Length * 8];
        for (var i = 0; i < raw.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 8), raw[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan((i * 8) + 4), 750);
        }

        // Act
        var table = CpuFrequency.ParseFrequencyTable(bytes);

        // Assert
        Assert.Equal(raw.Length, table.Length);
        Assert.Equal(first, table[0]);
        Assert.Equal(last, table[^1]);
    }
}
