using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Game.EditorTools
{
    /// <summary>
    /// AI 生成音效的落地标准化：裁掉首尾静音、混成单声道、峰值归一化、首尾淡入淡出。
    /// 生成模型经常给出几百毫秒前导静音和双声道文件：前者让 UI 点击音听起来"慢半拍"，
    /// 后者让体积翻倍。这里统一处理后再导入，保证所有 SFX 的听感与规格一致。
    /// </summary>
    public static class SfxNormalizer
    {
        public const float DefaultPeakDb = -3f;
        public const float TrimThreshold = 0.01f;
        const int MinTailPaddingMs = 10;

        public struct Result
        {
            public bool Ok;
            public string Message;
            public float OnsetMs;
            public float LengthSec;
            public float Peak;
            public int TrimmedHeadMs;
            public int TrimmedTailMs;
        }

        /// <summary>
        /// 就地标准化一个 wav 资源。返回原始起音位置，便于判断是否为"生成异常"（起音 &gt; 100ms 建议重生成）。
        /// </summary>
        public static Result NormalizeFile(string assetPath, float peakDb = DefaultPeakDb, int fadeInMs = 2, int fadeOutMs = 8)
        {
            var result = new Result { Ok = false, Message = string.Empty, OnsetMs = -1f };

            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip == null)
            {
                result.Message = "加载失败或不是 AudioClip：" + assetPath;
                return result;
            }

            int channels = clip.channels;
            int sampleRate = clip.frequency;
            int frameCount = clip.samples;

            var raw = new float[frameCount * channels];
            if (!clip.GetData(raw, 0))
            {
                result.Message = "无法读取采样数据（需 DecompressOnLoad）：" + assetPath;
                return result;
            }

            // 混成单声道：多声道取平均，避免单声道化后响度跳变
            var mono = new float[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                float sum = 0f;
                for (int c = 0; c < channels; c++) sum += raw[i * channels + c];
                mono[i] = sum / channels;
            }

            int firstLoud = -1;
            int lastLoud = -1;
            for (int i = 0; i < frameCount; i++)
            {
                if (Mathf.Abs(mono[i]) > TrimThreshold)
                {
                    if (firstLoud < 0) firstLoud = i;
                    lastLoud = i;
                }
            }

            if (firstLoud < 0)
            {
                result.Message = "整段接近静音，丢弃：" + assetPath;
                return result;
            }

            result.OnsetMs = firstLoud * 1000f / sampleRate;

            int headPad = sampleRate * MinTailPaddingMs / 1000;
            int start = Mathf.Max(0, firstLoud - headPad);
            int end = Mathf.Min(frameCount - 1, lastLoud + headPad);
            int length = end - start + 1;

            var trimmed = new float[length];
            Array.Copy(mono, start, trimmed, 0, length);

            // 峰值归一化
            float peak = 0f;
            for (int i = 0; i < length; i++) peak = Mathf.Max(peak, Mathf.Abs(trimmed[i]));
            float target = Mathf.Pow(10f, peakDb / 20f);
            if (peak > 0.0001f)
            {
                float gain = target / peak;
                for (int i = 0; i < length; i++) trimmed[i] = Mathf.Clamp(trimmed[i] * gain, -1f, 1f);
            }

            // 首尾淡化，避免裁剪点和归一化带来的爆音
            int fadeIn = Mathf.Min(length / 2, sampleRate * fadeInMs / 1000);
            int fadeOut = Mathf.Min(length / 2, sampleRate * fadeOutMs / 1000);
            for (int i = 0; i < fadeIn; i++) trimmed[i] *= (float)i / fadeIn;
            for (int i = 0; i < fadeOut; i++) trimmed[length - 1 - i] *= (float)i / fadeOut;

            WriteWav16(assetPath, trimmed, sampleRate);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            ApplySfxImportSettings(assetPath);

            result.Ok = true;
            result.LengthSec = (float)length / sampleRate;
            result.Peak = target;
            result.TrimmedHeadMs = Mathf.RoundToInt(start * 1000f / sampleRate);
            result.TrimmedTailMs = Mathf.RoundToInt((frameCount - 1 - end) * 1000f / sampleRate);
            result.Message = "OK";
            return result;
        }

        /// <summary>项目统一的 SFX 导入规格：单声道、44.1k 保持、Vorbis、DecompressOnLoad。</summary>
        public static void ApplySfxImportSettings(string assetPath, bool streaming = false)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
            if (importer == null) return;

            importer.forceToMono = true;
            importer.loadInBackground = streaming;

            var settings = importer.defaultSampleSettings;
            settings.loadType = streaming ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = streaming ? 0.55f : 0.5f;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        static void WriteWav16(string path, float[] samples, int sampleRate)
        {
            const int channels = 1;
            const int bitsPerSample = 16;
            int byteRate = sampleRate * channels * bitsPerSample / 8;
            short blockAlign = (short)(channels * bitsPerSample / 8);
            int dataLength = samples.Length * 2;

            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + dataLength);
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));

                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);
                writer.Write((short)1); // PCM
                writer.Write((short)channels);
                writer.Write(sampleRate);
                writer.Write(byteRate);
                writer.Write(blockAlign);
                writer.Write((short)bitsPerSample);

                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(dataLength);

                for (int i = 0; i < samples.Length; i++)
                {
                    short value = (short)Mathf.Clamp(Mathf.Round(samples[i] * 32767f), -32768f, 32767f);
                    writer.Write(value);
                }
            }
        }
    }
}
