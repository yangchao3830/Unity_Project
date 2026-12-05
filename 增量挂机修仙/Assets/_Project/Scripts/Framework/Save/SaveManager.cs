using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Framework.Save
{
    /// <summary>
    /// 存档管理：版本号 + 迁移 + 备份 + 原子写入。
    ///
    /// 存档分三层，写进存储的是一层信封：
    /// ┌ envelope ────────────────────────────┐
    /// │ version          存档结构版本号       │
    /// │ savedAtUnixSeconds 最后一次保存时间   │
    /// │ payload          游戏数据 JSON 字符串 │
    /// └──────────────────────────────────────┘
    /// payload 存成字符串而不是直接嵌套，是为了让迁移函数可以对「原始文本」做处理，
    /// 不必把历史版本的类结构一直保留在代码里。
    ///
    /// 写入策略：先把旧档复制到 .bak，再覆盖主档，最后 Flush。
    /// 主档损坏时（写一半被杀进程/浏览器异常关闭）加载会回退到 .bak。
    /// </summary>
    public sealed class SaveManager<TSave> where TSave : class
    {
        const string BackupSuffix = ".bak";

        readonly ISaveStorage _storage;
        readonly List<ISaveMigration> _migrations;
        readonly Func<TSave> _createDefault;

        /// <summary>存储里使用的键名。</summary>
        public string Key { get; }

        /// <summary>当前程序的存档结构版本号。</summary>
        public int CurrentVersion { get; }

        public SaveManager(
            ISaveStorage storage,
            string key,
            int currentVersion,
            Func<TSave> createDefault = null,
            IEnumerable<ISaveMigration> migrations = null)
        {
            if (storage == null) throw new ArgumentNullException(nameof(storage));
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("存档键不能为空", nameof(key));
            if (currentVersion < 1) throw new ArgumentOutOfRangeException(nameof(currentVersion), "存档版本号从 1 开始");

            _storage = storage;
            Key = key;
            CurrentVersion = currentVersion;
            _createDefault = createDefault;
            _migrations = migrations == null ? new List<ISaveMigration>() : new List<ISaveMigration>(migrations);
        }

        /// <summary>主档或备份任一存在即认为有存档。</summary>
        public bool HasSave => _storage.HasKey(Key) || _storage.HasKey(Key + BackupSuffix);

        /// <summary>最后一次保存的 Unix 秒（离线收益要用的那个时间点）。无存档时返回 0。</summary>
        public long LastSavedUnixSeconds
        {
            get
            {
                var envelope = TryReadEnvelope(out _);
                return envelope?.savedAtUnixSeconds ?? 0;
            }
        }

        /// <summary>新建一份默认存档（首次进入游戏）。</summary>
        public TSave CreateDefault() => _createDefault != null ? _createDefault() : null;

        /// <summary>加载存档。没有存档抛 SaveNotFoundException，建议首次启动用 TryLoad。</summary>
        public TSave Load()
        {
            Exception lastError = null;

            // 1. 先试主档
            string mainJson = _storage.Read(Key);
            if (!string.IsNullOrEmpty(mainJson))
            {
                try { return ReadPayload(mainJson); }
                catch (SaveVersionMismatchException) { throw; } // 版本问题不该用备份掩盖
                catch (Exception e) { lastError = e; }
            }

            // 2. 主档坏了就回退到备份
            string backupJson = _storage.Read(Key + BackupSuffix);
            if (!string.IsNullOrEmpty(backupJson))
            {
                try { return ReadPayload(backupJson); }
                catch (SaveVersionMismatchException) { throw; }
                catch (Exception e) { lastError = e; }
            }

            if (string.IsNullOrEmpty(mainJson) && string.IsNullOrEmpty(backupJson))
                throw new SaveNotFoundException($"没有找到存档：{Key}");

            throw new SaveCorruptedException($"存档 {Key} 与备份均无法解析", lastError);
        }

        /// <summary>安全加载版本：不抛异常，失败时返回 false 并给出原因，便于做「存档损坏」引导。</summary>
        public bool TryLoad(out TSave data, out string error)
        {
            try
            {
                data = Load();
                error = null;
                return true;
            }
            catch (Exception e)
            {
                data = null;
                error = e.Message;
                return false;
            }
        }

        /// <summary>保存。写入前把旧档复制为备份，保证写坏时还能回退一档。</summary>
        public void Save(TSave data, long savedAtUnixSeconds)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            string payload;
            try { payload = JsonUtility.ToJson(data); }
            catch (Exception e) { throw new SaveCorruptedException("存档数据无法序列化", e); }

            var envelope = new SaveEnvelope
            {
                version = CurrentVersion,
                savedAtUnixSeconds = savedAtUnixSeconds,
                payload = payload
            };

            string json = JsonUtility.ToJson(envelope);

            if (_storage.HasKey(Key))
            {
                string previous = _storage.Read(Key);
                if (!string.IsNullOrEmpty(previous)) _storage.Write(Key + BackupSuffix, previous);
            }

            _storage.Write(Key, json);
            _storage.Flush(); // 少这一次调用，WebGL 切后台就会丢档
        }

        /// <summary>删除主档与备份（重开 / 清档用）。</summary>
        public void Delete()
        {
            _storage.Delete(Key);
            _storage.Delete(Key + BackupSuffix);
            _storage.Flush();
        }

        // ---------------- 内部实现 ----------------

        SaveEnvelope TryReadEnvelope(out Exception error)
        {
            error = null;
            string json = _storage.Read(Key);
            if (string.IsNullOrEmpty(json))
            {
                json = _storage.Read(Key + BackupSuffix);
                if (string.IsNullOrEmpty(json)) return null;
            }

            try { return JsonUtility.FromJson<SaveEnvelope>(json); }
            catch (Exception e)
            {
                error = e;
                return null;
            }
        }

        TSave ReadPayload(string envelopeJson)
        {
            SaveEnvelope envelope;
            try { envelope = JsonUtility.FromJson<SaveEnvelope>(envelopeJson); }
            catch (Exception e) { throw new SaveCorruptedException("存档信封解析失败", e); }

            if (envelope == null || string.IsNullOrEmpty(envelope.payload))
                throw new SaveCorruptedException("存档信封为空或缺少 payload");

            if (envelope.version > CurrentVersion)
                throw new SaveVersionMismatchException(
                    $"存档版本 {envelope.version} 高于程序版本 {CurrentVersion}，请更新到最新客户端");

            string payload = Migrate(envelope.version, envelope.payload);

            try { return JsonUtility.FromJson<TSave>(payload); }
            catch (Exception e) { throw new SaveCorruptedException("存档内容解析失败", e); }
        }

        /// <summary>把 payload 逐版本升级到 CurrentVersion。缺任何一环都直接报错，不允许"凑合读"。</summary>
        string Migrate(int fromVersion, string payload)
        {
            int version = fromVersion;
            string current = payload;

            while (version < CurrentVersion)
            {
                ISaveMigration migration = null;
                for (int i = 0; i < _migrations.Count; i++)
                {
                    if (_migrations[i].FromVersion == version) { migration = _migrations[i]; break; }
                }

                if (migration == null)
                    throw new SaveVersionMismatchException(
                        $"缺少 v{version} → v{version + 1} 的存档迁移函数");

                current = migration.Migrate(current);
                version++;
            }

            return current;
        }

        [Serializable]
        sealed class SaveEnvelope
        {
            public int version;
            public long savedAtUnixSeconds;
            public string payload;
        }
    }
}
