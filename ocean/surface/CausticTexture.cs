using Godot;

namespace Ocean;

/// <summary>
/// The caustic pattern (Mushrook's): ridged cellular noise, seamless so the shader can simply repeat it.
/// </summary>
internal static class CausticTexture
{
    static ImageTexture _texture;

    public static ImageTexture Get() => _texture ??= Generate();

    static ImageTexture Generate()
    {
        var noise = new FastNoiseLite
        {
            Seed = 1,
            NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular,
            Frequency = 0.015f,
            FractalType = FastNoiseLite.FractalTypeEnum.Ridged,
            FractalOctaves = 3,
            FractalLacunarity = 1f,
            FractalGain = 5f,
        };
        var image = noise.GetSeamlessImage(512, 512, false, false, 0.1f, false);
        image.Convert(Image.Format.L8);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
