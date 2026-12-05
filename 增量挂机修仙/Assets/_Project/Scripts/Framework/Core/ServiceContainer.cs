using System;
using System.Collections.Generic;

namespace Game.Framework.Core
{
    /// <summary>
    /// 服务注册表：替代到处散落的单例（static Instance / FindObjectOfType）。
    /// 注册时按「接口类型」登记，业务代码只依赖接口，便于在编辑器下替换成假实现。
    /// </summary>
    public sealed class ServiceContainer
    {
        readonly Dictionary<Type, object> _map = new Dictionary<Type, object>(16);
        readonly List<object> _registered = new List<object>(16);

        /// <summary>已注册的服务实例（GameApp 用它收集 IService 并按顺序初始化）。</summary>
        public IReadOnlyList<object> Registered => _registered;

        /// <summary>注册服务。重复注册同一类型会抛异常，避免静默覆盖导致的诡异 bug。</summary>
        public void Register<T>(T service) where T : class
        {
            if (service == null) throw new ArgumentNullException(nameof(service));

            var type = typeof(T);
            if (_map.ContainsKey(type))
                throw new InvalidOperationException($"服务 {type.Name} 已经注册过，不能重复注册");

            _map.Add(type, service);
            _registered.Add(service);
        }

        /// <summary>取服务，未注册时抛异常（初始化顺序写错要立刻暴露，不要返回 null）。</summary>
        public T Get<T>() where T : class
        {
            if (_map.TryGetValue(typeof(T), out var service)) return (T)service;
            throw new KeyNotFoundException($"服务 {typeof(T).Name} 未注册，请检查 GameApp 的注册顺序");
        }

        public bool TryGet<T>(out T service) where T : class
        {
            if (_map.TryGetValue(typeof(T), out var found))
            {
                service = (T)found;
                return true;
            }

            service = null;
            return false;
        }

        public bool IsRegistered<T>() where T : class => _map.ContainsKey(typeof(T));

        public bool Remove<T>() where T : class
        {
            var type = typeof(T);
            if (!_map.TryGetValue(type, out var service)) return false;

            _map.Remove(type);
            _registered.Remove(service);
            return true;
        }

        public void Clear()
        {
            _map.Clear();
            _registered.Clear();
        }
    }
}
