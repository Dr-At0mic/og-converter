using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace OgConverter.Services
{
    /// <summary>
    /// Cuts the subject out of a picture with U2-Netp, a small salient-object segmentation network, entirely on this PC:
    /// the model is embedded in the assembly, ONNX Runtime runs it on the CPU, and nothing is uploaded. The result is a
    /// PNG the same size as the original, with the background faded to transparent and soft edges kept.
    /// </summary>
    public static class BackgroundRemovalService
    {
        public const string ToolId = "tool_remove_bg";

        private const int MaskSize = 320;
        private static readonly float[] Mean = { 0.485f, 0.456f, 0.406f };
        private static readonly float[] Std = { 0.229f, 0.224f, 0.225f };

        /// <summary>
        /// Removes the background and saves a transparent PNG beside the original. <paramref name="targetFor"/> picks the
        /// output path from ("png", suffix). Returns that path.
        /// </summary>
        public static Task<string> RemoveAsync(string sourcePath, Func<string, string, string> targetFor, IProgress<double>? progress = null) =>
            Task.Run(() => Remove(sourcePath, targetFor, progress));

        private static string Remove(string sourcePath, Func<string, string, string> targetFor, IProgress<double>? progress)
        {
            var loaded = ImageCodec.TryLoad(sourcePath, applyOrientation: true, maxDimension: 0)
                ?? throw new InvalidOperationException(ImageCodec.CantOpenPicture);

            var bgra = Platform.Images.ToBgra(loaded.Bitmap);
            progress?.Report(0.1);

            float[] mask = Predict(bgra);
            progress?.Report(0.85);

            // The network sees at most 320×320; grow its map back to the picture and use it as the alpha channel
            int width = bgra.Width, height = bgra.Height;
            byte[] pixels = bgra.Pixels;
            for (int y = 0; y < height; y++)
            {
                float maskY = (y + 0.5f) * MaskSize / height - 0.5f;
                for (int x = 0; x < width; x++)
                {
                    float alpha = SampleMask(mask, (x + 0.5f) * MaskSize / width - 0.5f, maskY);
                    // Clear the faint haze, keep the antialiased edge; fully opaque stays untouched
                    if (alpha < 0.02f) alpha = 0;
                    else if (alpha > 0.98f) alpha = 1;
                    // Scale the picture's own alpha: what was already transparent must stay transparent
                    int a = (y * width + x) * 4 + 3;
                    pixels[a] = (byte)(alpha * pixels[a] + 0.5f);
                }
            }

            var cutout = Platform.Images.FromPixels(width, height, loaded.Bitmap.DpiX, RasterFormat.Bgra32, pixels, width * 4);
            string target = targetFor("png", "_no_bg");
            ImageCodec.SavePng(cutout, target);
            progress?.Report(1);
            return target;
        }

        /// <summary>Runs the network on a 320×320 copy and returns its 320×320 alpha map, stretched to full contrast.</summary>
        private static float[] Predict(BgraImage image)
        {
            var small = Resize(image, MaskSize, MaskSize);
            var input = new DenseTensor<float>(new[] { 1, 3, MaskSize, MaskSize });
            for (int y = 0; y < MaskSize; y++)
            {
                for (int x = 0; x < MaskSize; x++)
                {
                    int i = (y * MaskSize + x) * 4;
                    // Transparent pixels are seen on white, not as the hidden colour (usually black) behind them
                    float opacity = small.Pixels[i + 3] / 255f;
                    float Channel(int offset) => small.Pixels[i + offset] / 255f * opacity + (1 - opacity);
                    input[0, 0, y, x] = (Channel(2) - Mean[0]) / Std[0]; // R
                    input[0, 1, y, x] = (Channel(1) - Mean[1]) / Std[1]; // G
                    input[0, 2, y, x] = (Channel(0) - Mean[2]) / Std[2]; // B
                }
            }

            // Built per picture (a fraction of a second) so the app goes back to its small idle footprint afterwards
            using var session = CreateSession();
            using var results = session.Run(new[] { NamedOnnxValue.CreateFromTensor(session.InputMetadata.Keys.First(), input) });
            var output = results.First().AsTensor<float>();

            var mask = new float[MaskSize * MaskSize];
            float min = float.MaxValue, max = float.MinValue;
            int k = 0;
            for (int y = 0; y < MaskSize; y++)
            {
                for (int x = 0; x < MaskSize; x++)
                {
                    float value = output[0, 0, y, x];
                    mask[k++] = value;
                    if (value < min) min = value;
                    if (value > max) max = value;
                }
            }

            // U2-Net already ends in a sigmoid, but photos often sit in a narrow band; stretch it like rembg does
            if (max - min > 0.01f)
            {
                for (int i = 0; i < mask.Length; i++) mask[i] = (mask[i] - min) / (max - min);
            }
            return mask;
        }

        private static InferenceSession CreateSession()
        {
            using Stream? stream = typeof(BackgroundRemovalService).Assembly.GetManifestResourceStream("OgConverter.Assets.u2netp.onnx");
            if (stream == null) throw new InvalidOperationException("The background-removal model is missing from this build.");
            using var model = new MemoryStream();
            stream.CopyTo(model);

            using var options = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                // One picture at a time; a few threads are faster than all of them competing with the queue
                IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
                InterOpNumThreads = 1
            };
            try
            {
                // Nothing about the user's pictures or PC is reported, not even to Windows' own event tracing
                OrtEnv.Instance().DisableTelemetryEvents();
                return new InferenceSession(model.ToArray(), options);
            }
            catch (Exception ex) when (ex is OnnxRuntimeException or DllNotFoundException or BadImageFormatException or TypeInitializationException)
            {
                throw new InvalidOperationException("Background removal isn't available on this PC.", ex);
            }
        }

        /// <summary>Straight BGRA bilinear scale; the system scalers are avoided so both apps produce the same mask.</summary>
        private static BgraImage Resize(BgraImage source, int width, int height)
        {
            var destination = new byte[width * height * 4];
            float scaleX = (float)source.Width / width;
            float scaleY = (float)source.Height / height;
            for (int y = 0; y < height; y++)
            {
                float sourceY = Math.Clamp((y + 0.5f) * scaleY - 0.5f, 0, source.Height - 1);
                int y0 = (int)sourceY, y1 = Math.Min(y0 + 1, source.Height - 1);
                float fy = sourceY - y0;
                for (int x = 0; x < width; x++)
                {
                    float sourceX = Math.Clamp((x + 0.5f) * scaleX - 0.5f, 0, source.Width - 1);
                    int x0 = (int)sourceX, x1 = Math.Min(x0 + 1, source.Width - 1);
                    float fx = sourceX - x0;
                    for (int c = 0; c < 4; c++)
                    {
                        float top = source.Pixels[(y0 * source.Width + x0) * 4 + c] * (1 - fx)
                                  + source.Pixels[(y0 * source.Width + x1) * 4 + c] * fx;
                        float bottom = source.Pixels[(y1 * source.Width + x0) * 4 + c] * (1 - fx)
                                     + source.Pixels[(y1 * source.Width + x1) * 4 + c] * fx;
                        destination[(y * width + x) * 4 + c] = (byte)(top * (1 - fy) + bottom * fy + 0.5f);
                    }
                }
            }
            return new BgraImage(width, height, destination);
        }

        private static float SampleMask(float[] mask, float x, float y)
        {
            float sourceX = Math.Clamp(x, 0, MaskSize - 1);
            float sourceY = Math.Clamp(y, 0, MaskSize - 1);
            int x0 = (int)sourceX, x1 = Math.Min(x0 + 1, MaskSize - 1);
            int y0 = (int)sourceY, y1 = Math.Min(y0 + 1, MaskSize - 1);
            float fx = sourceX - x0, fy = sourceY - y0;
            float top = mask[y0 * MaskSize + x0] * (1 - fx) + mask[y0 * MaskSize + x1] * fx;
            float bottom = mask[y1 * MaskSize + x0] * (1 - fx) + mask[y1 * MaskSize + x1] * fx;
            return top * (1 - fy) + bottom * fy;
        }
    }
}
