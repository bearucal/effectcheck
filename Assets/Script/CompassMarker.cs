using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Component for individual compass markers
/// Displays icon and distance information for tracked objects
/// </summary>
public class CompassMarker : MonoBehaviour
{
    [Header("UI 참조")]
    public Image iconImage;
    public Text distanceText;
    public Text nameText;

    [Header("아이콘 설정")]
    public Sprite defaultIcon;
    public Color defaultColor = Color.yellow;

    // Tag-specific icon mappings
    private Sprite currentIcon;
    private string objectName;
    private int distance;
    private string objectTag;

    /// <summary>
    /// Set marker information
    /// </summary>
    public void SetMarkerInfo(string name, int distanceInMeters, string tag)
    {
        objectName = name;
        distance = distanceInMeters;
        objectTag = tag;

        UpdateDisplay();
    }

    /// <summary>
    /// Update marker visual display
    /// </summary>
    private void UpdateDisplay()
    {
        // Update distance text
        if (distanceText != null)
        {
            distanceText.text = $"{distance}m";
        }

        // Update name text (optional, can be hidden)
        if (nameText != null)
        {
            nameText.text = objectName;
        }

        // Update icon based on tag
        if (iconImage != null)
        {
            iconImage.sprite = GetIconForTag(objectTag);
            iconImage.color = GetColorForTag(objectTag);
        }
    }

    /// <summary>
    /// Get icon sprite based on object tag
    /// Override this method to customize icons per tag
    /// </summary>
    private Sprite GetIconForTag(string tag)
    {
        // TODO: Add your custom icon mappings here
        // Example:
        // switch (tag)
        // {
        //     case "Enemy": return enemyIcon;
        //     case "Objective": return objectiveIcon;
        //     case "Item": return itemIcon;
        //     default: return defaultIcon;
        // }
        
        return defaultIcon;
    }

    /// <summary>
    /// Get color based on object tag
    /// Override this method to customize colors per tag
    /// </summary>
    private Color GetColorForTag(string tag)
    {
        // TODO: Add your custom color mappings here
        // Example:
        // switch (tag)
        // {
        //     case "Enemy": return Color.red;
        //     case "Objective": return Color.yellow;
        //     case "Item": return Color.cyan;
        //     default: return defaultColor;
        // }
        
        return defaultColor;
    }

    /// <summary>
    /// Set custom icon for this marker
    /// </summary>
    public void SetCustomIcon(Sprite icon)
    {
        currentIcon = icon;
        if (iconImage != null)
        {
            iconImage.sprite = icon;
        }
    }

    /// <summary>
    /// Set custom color for this marker
    /// </summary>
    public void SetCustomColor(Color color)
    {
        if (iconImage != null)
        {
            iconImage.color = color;
        }
    }
}
