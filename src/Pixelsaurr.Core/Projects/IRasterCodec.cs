using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Projects;

/// <summary>PNG encoding of raster layers, implemented in Pixelsaurr.Imaging so Core stays free of native image libraries.</summary>
public interface IRasterCodec
{
    byte[] EncodePng(PixelBuffer pixels);

    /// <exception cref="InvalidDataException">The data is not a decodable PNG.</exception>
    PixelBuffer DecodePng(byte[] png);
}
