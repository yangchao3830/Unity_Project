---
name: unity-testing
description: Unity Test Framework expert — EditMode tests, PlayMode tests, NUnit assertions, mock frameworks, test coverage, parameterized tests, Unity Test Runner. Use when writing unit tests, integration tests, implementing TDD, or integrating tests with CI.
---

# Unity Test Framework

## Setup

1. Install `com.unity.test-framework` (included by default).
2. `Window > General > Test Runner`.
3. EditMode tests: `Assets/Tests/EditMode/` (assembly: `Tests.EditMode`).
4. PlayMode tests: `Assets/Tests/PlayMode/` (assembly: `Tests.PlayMode`).

## EditMode Tests (Unit Tests)

```csharp
using NUnit.Framework;
using UnityEngine;

public class HealthSystemTests
{
    private HealthSystem _health;

    [SetUp]
    public void Setup()
    {
        _health = new HealthSystem(maxHealth: 100f);
    }

    [Test]
    public void TakeDamage_ReducesHealth()
    {
        _health.TakeDamage(30f);
        Assert.AreEqual(70f, _health.CurrentHealth);
    }

    [Test]
    public void TakeDamage_ClampsToZero()
    {
        _health.TakeDamage(200f);
        Assert.AreEqual(0f, _health.CurrentHealth);
    }

    [Test]
    public void Heal_RestoresHealth()
    {
        _health.TakeDamage(50f);
        _health.Heal(20f);
        Assert.AreEqual(70f, _health.CurrentHealth);
    }

    [Test]
    public void Heal_ClampsToMax()
    {
        _health.Heal(200f);
        Assert.AreEqual(100f, _health.CurrentHealth);
    }

    // Parameterized test
    [TestCase(10f, 90f)]
    [TestCase(50f, 50f)]
    [TestCase(100f, 0f)]
    [TestCase(150f, 0f)]
    public void TakeDamage_VariousAmounts(float damage, float expected)
    {
        _health.TakeDamage(damage);
        Assert.AreEqual(expected, _health.CurrentHealth);
    }

    // Exception testing
    [Test]
    public void TakeDamage_Negative_Throws()
    {
        Assert.Throws<System.ArgumentException>(() => _health.TakeDamage(-10f));
    }

    // Test with GameObject (requires test framework helpers)
    [Test]
    public void Component_AddsCorrectly()
    {
        var go = new GameObject("Test");
        var rb = go.AddComponent<Rigidbody>();
        Assert.IsNotNull(rb);
        Assert.AreEqual(1f, rb.mass); // Default mass
        Object.DestroyImmediate(go); // Cleanup
    }
}
```

## PlayMode Tests (Integration)

```csharp
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using System.Collections;
using UnityEngine.SceneManagement;

public class PlayerPlayModeTests
{
    [UnityTest]
    public IEnumerator Player_Moves_WhenInputGiven()
    {
        // Load test scene
        SceneManager.LoadScene("TestScene");
        yield return null; // Wait one frame for scene load

        var player = Object.FindObjectOfType<PlayerController>();
        Assert.IsNotNull(player, "Player not found in scene");

        Vector3 startPos = player.transform.position;

        // Simulate input
        InputTestFixture input = new InputTestFixture();
        // Or use reflection / mock input

        yield return new WaitForSeconds(0.5f);

        // Player should have moved
        Assert.AreNotEqual(startPos, player.transform.position);
    }

    [UnityTest]
    public IEnumerator Enemy_TakesDamage_WhenShot()
    {
        var enemy = new GameObject().AddComponent<Enemy>();
        enemy.Health = 100f;

        enemy.TakeDamage(30f);
        yield return null; // Let physics/update run

        Assert.AreEqual(70f, enemy.Health);
    }

    // Parameterized PlayMode test
    [UnityTest]
    [TestCase(1, ExpectedResult = null)]
    [TestCase(5, ExpectedResult = null)]
    public IEnumerator Player_Jumps_OnSpace(int jumpPower)
    {
        var player = new GameObject().AddComponent<PlayerController>();
        player.JumpForce = jumpPower;

        yield return new WaitForFixedUpdate();

        Assert.Greater(player.transform.position.y, 0f);
    }
}
```

## NUnit Assertions

```csharp
// Basic
Assert.IsTrue(condition);
Assert.IsFalse(condition);
Assert.IsNull(obj);
Assert.IsNotNull(obj);
Assert.AreEqual(expected, actual);
Assert.AreNotEqual(notExpected, actual);
Assert.AreSame(ref1, ref2); // Reference equality
Assert.AreEqual(5, list.Count);

// Float comparison (epsilon)
Assert.AreEqual(1f, actual, 0.001f); // Within 0.001

// Collections
Assert.Contains(item, collection);
Assert.IsNotEmpty(collection);
CollectionAssert.AreEqual(expected, actual);

// Exception
Assert.Throws<ArgumentException>(() => method());
Assert.DoesNotThrow(() => method());

// String
StringAssert.Contains("substring", actual);
StringAssert.StartsWith("prefix", actual);

// Conditional warnings (not failures)
Warn.If(actual < 0, "Value should not be negative");
Warn.Unless(actual > 0, "Value should be positive");
```

## Mocking (NSubstitute)

```csharp
// Install NSubstitute via NuGet or as Unity package
using NSubstitute;

[Test]
public void AudioManager_PlaySound_Called()
{
    var mockSource = Substitute.For<AudioSource>();
    var audioManager = new GameObject().AddComponent<AudioManager>();

    audioManager.Source = mockSource;
    audioManager.Play("jump");

    mockSource.Received().PlayOneShot(Arg.Any<AudioClip>());
}

[Test]
public void SaveSystem_Save_CallsWriteFile()
{
    var mockFile = Substitute.For<IFileService>();
    var saveSystem = new SaveSystem(mockFile);

    saveSystem.Save(new SaveData { level = 5 });

    mockFile.Received().WriteAllText(
        Arg.Any<string>(),
        Arg.Is<string>(s => s.Contains(""level":5")));
}
```

## Test Assembly Definition

```
Tests/EditMode/
├── Tests.EditMode.asmdef
└── HealthSystemTests.cs
```

```json
// Tests.EditMode.asmdef
{
    "name": "Tests.EditMode",
    "references": [
        "UnityEngine.TestRunner",
        "UnityEditor.TestRunner",
        "Assembly-CSharp"  // Reference your game code
    ],
    "includePlatforms": ["Editor"],
    "defines": ["UNITY_INCLUDE_TESTS"]
}
```

## CI Integration

```yaml
# GitHub Actions — run Unity tests
- name: Run Tests
  uses: game-ci/unity-test-runner@v4
  with:
    unityVersion: 2022.3.20f1
    testMode: EditMode
    artifactsPath: test-results
```

## Key Gotchas

1. **EditMode vs PlayMode**: EditMode = instant, no Unity lifecycle. PlayMode = runs in Play mode, can access GameObjects/physics but slower.
2. **Cleanup**: Always `Object.DestroyImmediate(go)` in EditMode tests. Use `[TearDown]` attribute.
3. **PlayMode scene loading**: Must `yield return null` after `SceneManager.LoadScene` — scene loads next frame.
4. **Input simulation**: Can't use `Input.GetKeyDown` in tests (no actual input). Use NSubstitute to mock input, or `InputTestFixture`.
5. **Assembly references**: Test assembly must reference your game assembly. If tests can't find your code, check `.asmdef` references.
6. **Parameterized UnityTest**: `[UnityTest]` with `[TestCase]` — `ExpectedResult` must be `null` (coroutines return IEnumerator).
7. **Time.timeScale**: Set to 0 in tests to freeze time, or to 100 to speed up long animations.
