using TMPro;
using UnityEngine;

/// <summary>
/// An upgrade icon in the altar window. Clicking it buys the upgrade with genii, and it stays on for the rest of the
/// run; clicking a bought upgrade does nothing. Bought upgrades are lit, the rest are greyed out and show the price.
/// </summary>
public class UpgradePickButton : AltarShopButton
{
    [Tooltip("The upgrade given to the player when this button is clicked. It also sets the price.")]
    [SerializeField] private BowUpgrade upgrade;

    [Header("Texts (optional, filled from the upgrade)")]
    [Tooltip("Text set to the upgrade's Display Name when the window loads. Empty = left as it is.")]
    [SerializeField] private TMP_Text nameText;
    [Tooltip("Text set to the upgrade's Description when the window loads. Empty = left as it is.")]
    [SerializeField] private TMP_Text descriptionText;

    protected override int Cost => upgrade.GeniiCost;
    protected override string ItemKind => "upgrade";
    protected override string ItemName => upgrade != null ? upgrade.name : "";
    protected override bool IsOwned => Bow.Upgrades.Has(upgrade);
    protected override bool IsLit => IsOwned;
    protected override bool IsValid => upgrade != null;
    protected override string TooltipTitle => upgrade.DisplayName;
    protected override string TooltipDescription => upgrade.Description;

    protected override void Awake()
    {
        base.Awake();
        if (upgrade == null)
        {
            Debug.LogError("Assign a BowUpgrade to UpgradePickButton.", this);
            return;
        }

        // Written from the asset, so the text only has to be kept up to date in one place.
        if (nameText != null) nameText.text = upgrade.DisplayName;
        if (descriptionText != null) descriptionText.text = upgrade.Description;
    }

    protected override void Unlock() => Bow.Upgrades.Add(upgrade);

    protected override void Subscribe(bool subscribe)
    {
        if (subscribe) Bow.Upgrades.Changed += Refresh;
        else Bow.Upgrades.Changed -= Refresh;
    }
}
