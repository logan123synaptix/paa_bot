namespace SimplePLC.Provisioning.Core.Crypto;

/// <summary>
/// Bộ tính mã kiểm tra toàn vẹn <c>CRC-32 (IEEE 802.3 / ISO-HDLC)</c>
/// với đa thức phản chiếu <c>0xEDB88320</c>, giá trị khởi tạo <c>0xFFFFFFFF</c> và XOR cuối <c>0xFFFFFFFF</c>.
/// </summary>
public static class Crc32Ieee8023
{
    private static readonly uint[] LookupTable = BuildTable();

    /// <summary>
    /// Tính giá trị CRC-32 (IEEE 802.3) trên vùng dữ liệu đầu vào.
    /// </summary>
    /// <param name="data">Dữ liệu cần tính CRC-32 (ví dụ <c>bytes[0x00..0xFB]</c> dài 252 bytes).</param>
    /// <returns>Giá trị CRC-32 32-bit không dấu.</returns>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
        {
            crc = (crc >> 8) ^ LookupTable[(crc ^ b) & 0xFF];
        }
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }
            table[i] = c;
        }
        return table;
    }
}
