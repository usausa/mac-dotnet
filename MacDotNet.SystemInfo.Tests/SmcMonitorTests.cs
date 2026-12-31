namespace MacDotNet.SystemInfo;

using System.Buffers.Binary;
using System.Text;

public sealed class SmcMonitorTests
{
    [Theory]
    [InlineData("flt ", new byte[] { 0x00, 0x00, 0x48, 0x41 }, 12.5)]
    [InlineData("ioft", new byte[] { 0x00, 0x80, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00 }, 12.5)]
    [InlineData("ioft", new byte[] { 0x00, 0x80, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, -0.5)]
    [InlineData("sp78", new byte[] { 0x2A, 0x80 }, 42.5)]
    [InlineData("sp78", new byte[] { 0xFF, 0x80 }, -0.5)]
    [InlineData("sp96", new byte[] { 0x05, 0x00 }, 20.0)]
    [InlineData("sp2d", new byte[] { 0x24, 0x00 }, 1.125)]
    [InlineData("sp4b", new byte[] { 0x28, 0x00 }, 5.0)]
    [InlineData("fp88", new byte[] { 0x0C, 0x80 }, 12.5)]
    [InlineData("fp88", new byte[] { 0xFF, 0x80 }, 255.5)]
    [InlineData("fpe2", new byte[] { 0x12, 0xC0 }, 1200.0)]
    public void SupportedTypeIsDecoded(string type, byte[] bytes, double expected)
    {
        // Act & Assert
        Assert.Equal(expected, SmcMonitor.DecodeValue(bytes, ToDataType(type), (uint)bytes.Length));
    }

    [Theory]
    [InlineData("ui8 ", 1)]
    [InlineData("ui16", 2)]
    [InlineData("ui32", 4)]
    [InlineData("si16", 2)]
    [InlineData("si32", 4)]
    [InlineData("hex_", 4)]
    [InlineData("flag", 1)]
    [InlineData("flt ", 2)]
    [InlineData("sp78", 4)]
    [InlineData("spxx", 2)]
    public void UnsupportedTypeIsNotDecoded(string type, int length)
    {
        // Arrange
        var bytes = new byte[length];
        bytes[0] = 0x0D;

        // Act & Assert
        Assert.Null(SmcMonitor.DecodeValue(bytes, ToDataType(type), (uint)bytes.Length));
    }

    private static uint ToDataType(string type) => BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(type));
}
