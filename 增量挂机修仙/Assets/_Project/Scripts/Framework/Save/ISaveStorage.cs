using System;

namespace Game.Framework.Save
{
    /// <summary>
    /// 存档存储适配器。不同平台落盘方式不同（PlayerPrefs / 小游戏 localStorage / 云存档），
    /// 存档逻辑只依赖这个接口，换平台不需要动业务代码。
    /// </summary>
    public interface ISaveStorage
    {
        bool HasKey(string key);

        /// <summary>读字符串。键不存在时返回 null。</summary>
        string Read(string key);

        void Write(string key, string value);

        void Delete(string key);

        /// <summary>
        /// 立即落盘。WebGL 上写入是异步刷到浏览器存储的，
        /// 切后台/关页面前不显式 Flush 会丢档，所以这个调用不能省。
        /// </summary>
        void Flush();
    }

    /// <summary>WebGL / 小游戏 / 移动端通用实现，基于 PlayerPrefs。</summary>
    public sealed class PlayerPrefsSaveStorage : ISaveStorage
    {
        public bool HasKey(string key) => UnityEngine.PlayerPrefs.HasKey(key);

        public string Read(string key)
            => UnityEngine.PlayerPrefs.HasKey(key) ? UnityEngine.PlayerPrefs.GetString(key, null) : null;

        public void Write(string key, string value) => UnityEngine.PlayerPrefs.SetString(key, value);

        public void Delete(string key)
        {
            if (UnityEngine.PlayerPrefs.HasKey(key)) UnityEngine.PlayerPrefs.DeleteKey(key);
        }

        public void Flush() => UnityEngine.PlayerPrefs.Save();
    }

    /// <summary>
    /// 内存存储，用于单测和数值模拟器。
    /// 生产代码不应使用（关掉进程就没了）。
    /// </summary>
    public sealed class MemorySaveStorage : ISaveStorage
    {
        readonly System.Collections.Generic.Dictionary<string, string> _data
            = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);

        public int FlushCount { get; private set; }

        public bool HasKey(string key) => _data.ContainsKey(key);

        public string Read(string key) => _data.TryGetValue(key, out var value) ? value : null;

        public void Write(string key, string value) => _data[key] = value;

        public void Delete(string key) => _data.Remove(key);

        public void Flush() => FlushCount++;
    }
}
