
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HUD image showing the currently selected special arrow.
/// Assign three arrow sprites and one default sprite.
/// </summary>
public class SpecialArrowUIImage : MonoBehaviour
{
    [Header("UI Image")]
    [SerializeField] private Image arrowImage;

    [Header("Arrow Sprites")]
    [Tooltip("Element 0-2: Special arrows. Element 3: No arrow selected.")]
    [SerializeField] private Sprite[] arrowSprites = new Sprite[4];

    private BowCombat bow;

    private void Awake()
    {
        if (arrowImage == null)
            arrowImage = GetComponent<Image>();

        bow = FindAnyObjectByType<BowCombat>();

        if (arrowImage == null || bow == null)
        {
            Debug.LogError(
                "SpecialArrowUIImage needs a UI Image and a BowCombat on the player.",
                this
            );

            enabled = false;
        }
    }

    private void OnEnable()
    {
        if (bow == null) return;

        bow.ArrowChanged += OnArrowChanged;
        Refresh();
    }

    private void OnDisable()
    {
        if (bow != null)
            bow.ArrowChanged -= OnArrowChanged;
    }

    private void OnArrowChanged(GameObject arrow)
    {
        Refresh();
    }

    private void Refresh()
    {
        GameObject arrow = bow.SpecialArrowPrefab;

        // No special arrow selected: show default image.
        if (arrow == null)
        {
            SetSprite(3);
            return;
        }

        // Find which special arrow slot is selected.
        int slot = -1;

        for (int i = 0; i < bow.SpecialArrowSlots.Count; i++)
        {
            if (bow.SpecialArrowSlots[i] == arrow)
            {
                slot = i;
                break;
            }
        }

        // Show the corresponding arrow image.
        if (slot >= 0 && slot < 3)
        {
            SetSprite(slot);
        }
        else
        {
            SetSprite(3);
        }
    }

    private void SetSprite(int index)
    {
        if (arrowSprites == null ||
            index >= arrowSprites.Length ||
            arrowSprites[index] == null)
        {
            arrowImage.enabled = false;
            return;
        }

        arrowImage.sprite = arrowSprites[index];
        arrowImage.enabled = true;
    }
}
