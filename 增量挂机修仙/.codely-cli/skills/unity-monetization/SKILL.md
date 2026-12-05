---
name: unity-monetization
description: Unity monetization expert — Unity IAP in-app purchases, AdMob/Unity Ads, subscription systems, rewarded ads, interstitials, banner ads, paywall design. Use when implementing IAP systems, ad integration, subscription validation, or sandbox testing for F2P games.
---

# Unity Monetization (IAP & Ads)

## Unity IAP Setup

1. Install `com.unity.purchasing` (Unity IAP).
2. `Services > In-App Purchasing > Enable`.
3. Define products in IAP Catalog (Editor window or code).

## IAP Implementation

```csharp
using UnityEngine.Purchasing;
using UnityEngine.Purchasing.Security;

public class IAPManager : MonoBehaviour, IStoreListener
{
    private IStoreController _controller;
    private IExtensionProvider _extensions;

    // Product IDs
    public const string COINS_100 = "coins_100";
    public const string COINS_500 = "coins_500";
    public const string NO_ADS = "no_ads";
    public const string SUBSCRIPTION = "vip_monthly";

    void Start()
    {
        var builder = ConfigurationBuilder.Instance(StandardPurchasingModule.Instance());

        // Consumable (can buy multiple times)
        builder.AddProduct(COINS_100, ProductType.Consumable);
        builder.AddProduct(COINS_500, ProductType.Consumable);

        // Non-consumable (buy once, owned forever)
        builder.AddProduct(NO_ADS, ProductType.NonConsumable);

        // Subscription
        builder.AddProduct(SUBSCRIPTION, ProductType.Subscription);

        UnityPurchasing.Initialize(this, builder);
    }

    // IStoreListener
    public void OnInitialized(IStoreController controller, IExtensionProvider extensions)
    {
        _controller = controller;
        _extensions = extensions;
        Debug.Log("IAP initialized successfully");
    }

    public void OnInitializeFailed(InitializationFailureReason error)
    {
        Debug.LogError($"IAP init failed: {error}");
    }

    public void OnInitializeFailed(InitializationFailureReason error, string message)
    {
        Debug.LogError($"IAP init failed: {error} - {message}");
    }

    // Purchase flow
    public void Buy(string productId)
    {
        _controller.InitiatePurchase(productId);
    }

    public PurchaseProcessingResult ProcessPurchase(PurchaseEventArgs args)
    {
        string id = args.purchasedProduct.definition.id;

        switch (id)
        {
            case COINS_100:
                GameManager.Instance.AddCoins(100);
                break;
            case COINS_500:
                GameManager.Instance.AddCoins(500);
                break;
            case NO_ADS:
                PlayerPrefs.SetInt("NoAds", 1);
                break;
            case SUBSCRIPTION:
                ActivateSubscription();
                break;
        }

        return PurchaseProcessingResult.Complete;
    }

    public void OnPurchaseFailed(Product product, PurchaseFailureReason reason)
    {
        Debug.LogWarning($"Purchase failed: {product.definition.id} - {reason}");
    }

    // Restore purchases (iOS requires this)
    public void RestorePurchases()
    {
        _extensions.GetExtension<IAppleExtensions>().RestoreTransactions((result) => {
            Debug.Log($"Restore result: {result}");
        });
    }

    // Receipt validation (anti-piracy)
    private bool ValidateReceipt(string receipt)
    {
        var validator = new CrossPlatformValidator(
            GooglePlayTangle.Data(),
            AppleTangle.Data(),
            Application.identifier);

        try
        {
            var result = validator.Validate(receipt);
            return true;
        }
        catch (IAPSecurityException)
        {
            return false; // Invalid receipt
        }
    }
}
```

## Product Types

| Type | Use case | Example |
|------|----------|---------|
| Consumable | Reusable currency | Coins, gems, energy |
| NonConsumable | One-time purchase | Remove ads, unlock level |
| Subscription | Time-based access | VIP monthly, battle pass |

## Unity Ads

```csharp
using UnityEngine.Advertisements;

public class AdsManager : MonoBehaviour, IUnityAdsLoadListener, IUnityAdsShowListener
{
    [SerializeField] private string _androidAdUnitId = "Rewarded_Android";
    [SerializeField] private string _iOSAdUnitId = "Rewarded_iOS";
    [SerializeField] private bool _testMode = true;

    private string _adUnitId;

    void Awake()
    {
        _adUnitId = Application.platform == RuntimePlatform.IPhonePlayer
            ? _iOSAdUnitId : _androidAdUnitId;
    }

    public void LoadAd()
    {
        if (!Advertisement.isInitialized)
        {
            Advertisement.Initialize("YOUR_GAME_ID", _testMode, this);
        }
        Advertisement.Load(_adUnitId, this);
    }

    public void ShowAd()
    {
        Advertisement.Show(_adUnitId, this);
    }

    // IUnityAdsLoadListener
    public void OnUnityAdsAdLoaded(string adUnitId)
    {
        Debug.Log("Ad loaded successfully");
    }

    public void OnUnityAdsFailedToLoad(string adUnitId, UnityAdsLoadError error, string message)
    {
        Debug.LogError($"Ad load failed: {error} - {message}");
    }

    // IUnityAdsShowListener
    public void OnUnityAdsShowComplete(string adUnitId, UnityAdsShowCompletionState showCompletionState)
    {
        if (showCompletionState == UnityAdsShowCompletionState.COMPLETED)
        {
            // Reward the player
            GameManager.Instance.AddCoins(50);
            Debug.Log("Rewarded ad completed — +50 coins");
        }
        // Reload for next time
        LoadAd();
    }

    public void OnUnityAdsShowFailure(string adUnitId, UnityAdsShowError error, string message)
    {
        Debug.LogError($"Ad show failed: {error} - {message}");
        LoadAd();
    }

    public void OnUnityAdsShowStart(string adUnitId) { /* Mute audio */ }
    public void OnUnityAdsShowClick(string adUnitId) { /* Track analytics */ }
}
```

## Ad Types

| Type | Trigger | Reward |
|------|---------|--------|
| Rewarded | Player taps "Watch Ad" button | Coins, revive, bonus |
| Interstitial | Between levels / on death | None (forced) |
| Banner | Always visible at bottom/top | None (passive) |

## Subscription Management

```csharp
public class SubscriptionManager : MonoBehaviour
{
    public const string SUBSCRIPTION_ID = "vip_monthly";

    public bool IsSubscribed { get; private set; }
    public DateTime ExpiryDate { get; private set; }

    public void OnPurchase(PurchaseEventArgs args)
    {
        // Parse subscription metadata
        var product = args.purchasedProduct;
        var metadata = product.metadata;

        // Check receipt for subscription info
        var receipt = product.receipt;
        // Parse receipt to get expiry date (platform-specific)

        IsSubscribed = true;
        ExpiryDate = DateTime.Now.AddDays(30); // Approximate
        PlayerPrefs.SetString("sub_expiry", ExpiryDate.ToBinary().ToString());

        ActivateVipBenefits();
    }

    void CheckSubscription()
    {
        if (PlayerPrefs.HasKey("sub_expiry"))
        {
            long binary = long.Parse(PlayerPrefs.GetString("sub_expiry"));
            ExpiryDate = DateTime.FromBinary(binary);

            if (DateTime.Now < ExpiryDate)
            {
                IsSubscribed = true;
                ActivateVipBenefits();
            }
            else
            {
                IsSubscribed = false;
                DeactivateVipBenefits();
            }
        }
    }

    void ActivateVipBenefits() { /* Daily bonus, exclusive skins, etc. */ }
    void DeactivateVipBenefits() { /* Remove VIP perks */ }
}
```

## Key Gotchas

1. **Sandbox testing**: Use Apple Sandbox (TestFlight) / Google Play Internal Testing for IAP. Never test with real money.
2. **Receipt validation**: Always validate receipts server-side for real money transactions. Client-side validation can be bypassed.
3. **Restore purchases**: Apple requires a "Restore Purchases" button for non-consumable items. Google Play restores automatically.
4. **Ad frequency**: Don't show interstitials too often (player retention drops). Max 1 per 2-3 minutes, never mid-action.
5. **Rewarded ads**: Always check if ad is loaded before showing the "Watch Ad" button. If not loaded, hide the button.
6. **Subscription validation**: Subscriptions can be cancelled/refunded. Check subscription status on app launch via server-side receipt validation.
7. **NoAds flag**: Store as a non-consumable IAP. Check `PlayerPrefs.GetInt("NoAds", 0) == 0` before showing ads.
8. **Platform-specific**: IAP product IDs differ between iOS and Google Play. Use `ConfigurationBuilder` with platform-specific IDs.
