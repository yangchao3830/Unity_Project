---
name: unity-code-patterns
description: Unity code patterns and architecture expert — Singleton, State Machine, Event Bus, Observer, Object Pool, Command, Strategy patterns implemented in Unity/C#. Use when designing maintainable game architecture, decoupling systems, or building scalable code structures for medium-to-large projects.
---

# Unity Code Patterns & Architecture

## Singleton (MonoBehaviour)

```csharp
// Basic singleton
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }
    void Awake() {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }
}

// Generic singleton base class
public abstract class Singleton<T> : MonoBehaviour where T : MonoBehaviour
{
    public static T Instance { get; private set; }
    protected virtual void Awake() {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this as T;
    }
}

// Usage
public class AudioManager : Singleton<AudioManager> { }
// Access: AudioManager.Instance.PlaySound("jump");
```

## State Machine

```csharp
// Generic state machine
public interface IState
{
    void Enter();
    void Execute();
    void Exit();
}

public class StateMachine<T>
{
    private T _owner;
    private IState _currentState;

    public IState CurrentState => _currentState;

    public StateMachine(T owner) { _owner = owner; }

    public void ChangeState(IState newState)
    {
        _currentState?.Exit();
        _currentState = newState;
        _currentState?.Enter();
    }

    public void Update() => _currentState?.Execute();
}

// Example: Enemy AI states
public class IdleState : IState
{
    private EnemyAI _enemy;
    public IdleState(EnemyAI enemy) { _enemy = enemy; }
    public void Enter() { /* Play idle animation */ }
    public void Execute()
    {
        if (_enemy.CanSeePlayer())
            _enemy.StateMachine.ChangeState(new ChaseState(_enemy));
    }
    public void Exit() { }
}

public class ChaseState : IState
{
    private EnemyAI _enemy;
    public void Enter() { /* Play run animation */ }
    public void Execute()
    {
        _enemy.MoveTo(_enemy.Player.position);
        if (Vector3.Distance(_enemy.transform.position, _enemy.Player.position) < 2f)
            _enemy.StateMachine.ChangeState(new AttackState(_enemy));
    }
    public void Exit() { }
}
```

## Event Bus

```csharp
// Centralized event system — fully decoupled
public static class EventBus
{
    private static readonly Dictionary<string, Action> _events = new();

    public static void Subscribe(string eventName, Action handler)
    {
        if (!_events.ContainsKey(eventName))
            _events[eventName] = handler;
        else
            _events[eventName] += handler;
    }

    public static void Unsubscribe(string eventName, Action handler)
    {
        if (_events.ContainsKey(eventName))
            _events[eventName] -= handler;
    }

    public static void Publish(string eventName)
    {
        if (_events.TryGetValue(eventName, out var handler))
            handler?.Invoke();
    }
}

// Typed version
public static class EventBus<T> where T : struct
{
    private static readonly Dictionary<string, Action<T>> _events = new();

    public static void Subscribe(string key, Action<T> handler)
    {
        if (!_events.ContainsKey(key)) _events[key] = handler;
        else _events[key] += handler;
    }

    public static void Unsubscribe(string key, Action<T> handler)
    {
        if (_events.ContainsKey(key)) _events[key] -= handler;
    }

    public static void Publish(string key, T args)
    {
        if (_events.TryGetValue(key, out var handler))
            handler?.Invoke(args);
    }
}

// Usage
EventBus.Subscribe("PlayerDied", OnPlayerDied);
EventBus.Publish("PlayerDied");

// With args
EventBus<int>.Subscribe("ScoreChanged", OnScoreChanged);
EventBus<int>.Publish("ScoreChanged", 100);
```

## Observer Pattern (C# events)

```csharp
// Subject — the thing being observed
public class HealthSystem : MonoBehaviour
{
    public event Action<float> OnHealthChanged;
    public event Action OnDeath;

    [SerializeField] private float _maxHealth = 100f;
    private float _currentHealth;

    public void TakeDamage(float amount)
    {
        _currentHealth = Mathf.Max(0, _currentHealth - amount);
        OnHealthChanged?.Invoke(_currentHealth / _maxHealth);
        if (_currentHealth <= 0) OnDeath?.Invoke();
    }
}

// Observer — listens to changes
public class HealthBar : MonoBehaviour
{
    [SerializeField] private HealthSystem _health;
    [SerializeField] private Image _bar;

    void OnEnable()
    {
        _health.OnHealthChanged += UpdateBar;
        _health.OnDeath += OnPlayerDeath;
    }

    void OnDisable() // CRITICAL: always unsubscribe
    {
        _health.OnHealthChanged -= UpdateBar;
        _health.OnDeath -= OnPlayerDeath;
    }

    void UpdateBar(float ratio) => _bar.fillAmount = ratio;
    void OnPlayerDeath() { /* Show game over */ }
}
```

## Object Pool

```csharp
// Generic object pool
public class ObjectPool<T> where T : Component
{
    private readonly T _prefab;
    private readonly Queue<T> _pool = new();
    private readonly Transform _parent;

    public ObjectPool(T prefab, int initialSize, Transform parent)
    {
        _prefab = prefab;
        _parent = parent;
        for (int i = 0; i < initialSize; i++)
        {
            var obj = Object.Instantiate(prefab, _parent);
            obj.gameObject.SetActive(false);
            _pool.Enqueue(obj);
        }
    }

    public T Get()
    {
        if (_pool.Count > 0)
        {
            var obj = _pool.Dequeue();
            obj.gameObject.SetActive(true);
            return obj;
        }
        return Object.Instantiate(_prefab, _parent);
    }

    public void Release(T obj)
    {
        obj.gameObject.SetActive(false);
        _pool.Enqueue(obj);
    }
}

// Unity 2021+ built-in pool
using UnityEngine.Pool;
var pool = new ObjectPool<GameObject>(
    createFunc: () => Instantiate(prefab),
    actionOnGet: go => go.SetActive(true),
    actionOnRelease: go => go.SetActive(false),
    actionOnDestroy: Destroy,
    collectionCheck: true,
    defaultCapacity: 10,
    maxSize: 100
);
```

## Strategy Pattern

```csharp
// Swap behavior at runtime
public interface IAttackStrategy
{
    void Attack(Enemy target);
}

public class MeleeAttack : IAttackStrategy
{
    public void Attack(Enemy target) { /* Sword swing */ }
}

public class RangedAttack : IAttackStrategy
{
    public void Attack(Enemy target) { /* Fire arrow */ }
}

public class Character : MonoBehaviour
{
    private IAttackStrategy _attackStrategy;

    public void SetStrategy(IAttackStrategy strategy) => _attackStrategy = strategy;

    public void Attack(Enemy target) => _attackStrategy?.Attack(target);
}
```

## Key Gotchas

1. **Singleton abuse**: Don't make everything a singleton. It creates hidden coupling. Use for truly global services (GameManager, AudioManager).
2. **Event unsubscribe**: ALWAYS unsubscribe in `OnDisable()`. Leaked subscriptions cause NRE and double-execution.
3. **State machine allocation**: Creating `new IdleState()` every transition allocates GC. Cache states or use struct-based states.
4. **Event bus memory**: Static dictionaries persist across scene loads. Clear on scene change: `EventBus._events.Clear()` (or use non-static).
5. **Object pool reset**: When releasing to pool, reset ALL state (velocity, position, health). Stale state = bugs.
6. **Coroutine ownership**: Coroutines run on the MonoBehaviour that starts them. If it's disabled/destroyed, coroutine stops.
7. **Interface vs abstract class**: Interfaces for contracts (IState, IAttackStrategy). Abstract classes for shared implementation. Prefer interfaces.
