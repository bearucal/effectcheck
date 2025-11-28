using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Compass Bar Controller for Unity
/// Displays a horizontal compass bar with cardinal directions, degree markers, and custom object markers
/// </summary>
public class CompassBarController : MonoBehaviour
{
    [Header("나침반 설정")]
    [Tooltip("플레이어 카메라 Transform (회전 추적용)")]
    public Transform playerCamera;
    
    [Tooltip("나침반 바의 너비 (픽셀)")]
    public float compassWidth = 800f;
    
    [Tooltip("각도 눈금 간격 (픽셀)")]
    public float degreeSpacing = 2f;
    
    [Tooltip("회전 보간 속도 (높을수록 빠름)")]
    [Range(0.01f, 1f)]
    public float rotationSmoothSpeed = 0.15f;

    [Header("UI 참조")]
    [Tooltip("모든 눈금을 담을 부모 Transform")]
    public RectTransform ticksContainer;
    
    [Tooltip("모든 마커를 담을 부모 Transform")]
    public RectTransform markersContainer;
    
    [Tooltip("주요 눈금 프리팹 (30도 간격)")]
    public GameObject majorTickPrefab;
    
    [Tooltip("보조 눈금 프리팹 (10도 간격)")]
    public GameObject minorTickPrefab;
    
    [Tooltip("방위 표시 프리팹 (N, S, E, W)")]
    public GameObject cardinalTickPrefab;
    
    [Tooltip("커스텀 객체 마커 프리팹")]
    public GameObject markerPrefab;
    
    [Tooltip("현재 방향을 표시할 Text 요소")]
    public Text headingText;

    [Header("마커 설정")]
    [Tooltip("나침반에 표시할 객체의 태그 목록")]
    public string[] trackedTags = new string[] { "Enemy", "Objective", "Item" };
    
    [Tooltip("마커를 표시할 최대 거리 (미터)")]
    public float maxMarkerDistance = 200f;
    
    [Tooltip("마커 위치 업데이트 주기 (초)")]
    public float markerUpdateInterval = 0.1f;

    // Private variables
    private float currentRotation = 0f;
    private float targetRotation = 0f;
    private Dictionary<string, GameObject> tickMarks = new Dictionary<string, GameObject>();
    private Dictionary<GameObject, CompassMarker> activeMarkers = new Dictionary<GameObject, CompassMarker>();
    private float lastMarkerUpdate = 0f;

    private void Start()
    {
        if (playerCamera == null)
        {
            playerCamera = Camera.main.transform;
        }

        InitializeCompass();
    }

    private void Update()
    {
        UpdateRotation();
        UpdateCompassPosition();
        
        // Update markers at specified interval
        if (Time.time - lastMarkerUpdate >= markerUpdateInterval)
        {
            UpdateMarkers();
            lastMarkerUpdate = Time.time;
        }
    }

    /// <summary>
    /// Initialize compass with degree ticks and cardinal directions
    /// </summary>
    private void InitializeCompass()
    {
        tickMarks.Clear();

        // Create ticks for 0-360 degrees
        for (int degree = 0; degree < 360; degree += 10)
        {
            bool isCardinal = degree % 90 == 0;
            bool isMajor = degree % 30 == 0;

            GameObject tickPrefab = isCardinal ? cardinalTickPrefab : (isMajor ? majorTickPrefab : minorTickPrefab);
            
            if (tickPrefab != null)
            {
                GameObject tick = Instantiate(tickPrefab, ticksContainer);
                tick.name = $"Tick_{degree}";
                
                // Set cardinal direction text
                if (isCardinal)
                {
                    Text cardinalText = tick.GetComponentInChildren<Text>();
                    if (cardinalText != null)
                    {
                        cardinalText.text = GetCardinalDirection(degree);
                    }
                }
                else if (isMajor)
                {
                    Text degreeText = tick.GetComponentInChildren<Text>();
                    if (degreeText != null)
                    {
                        degreeText.text = degree.ToString();
                    }
                }

                tickMarks.Add($"tick_{degree}", tick);
            }
        }
    }

    /// <summary>
    /// Update player rotation with smooth interpolation
    /// </summary>
    private void UpdateRotation()
    {
        // Get target rotation from camera Y axis
        targetRotation = playerCamera.eulerAngles.y;

        // Calculate shortest rotation path
        float diff = targetRotation - currentRotation;
        
        // Normalize to -180 to 180 range
        while (diff > 180f) diff -= 360f;
        while (diff < -180f) diff += 360f;

        // Smooth interpolation
        currentRotation += diff * rotationSmoothSpeed;

        // Keep in 0-360 range
        currentRotation = (currentRotation % 360f + 360f) % 360f;

        // Update heading display
        if (headingText != null)
        {
            headingText.text = $"Heading: {Mathf.RoundToInt(currentRotation)}°";
        }
    }

    /// <summary>
    /// Update positions of all compass elements based on current rotation
    /// </summary>
    private void UpdateCompassPosition()
    {
        foreach (var kvp in tickMarks)
        {
            string key = kvp.Key;
            GameObject tick = kvp.Value;
            
            // Extract degree from key
            int degree = int.Parse(key.Replace("tick_", ""));
            
            // Calculate offset with continuous wrapping
            float offset = GetAngularOffset(degree);
            
            // Hide if too far off screen
            if (Mathf.Abs(offset) > compassWidth / 2f + 100f)
            {
                tick.SetActive(false);
            }
            else
            {
                tick.SetActive(true);
                RectTransform rectTransform = tick.GetComponent<RectTransform>();
                rectTransform.anchoredPosition = new Vector2(offset, rectTransform.anchoredPosition.y);
            }
        }
    }

    /// <summary>
    /// Update markers for tracked objects
    /// </summary>
    private void UpdateMarkers()
    {
        // Clear old markers
        foreach (var marker in activeMarkers.Values)
        {
            if (marker.gameObject != null)
            {
                Destroy(marker.gameObject);
            }
        }
        activeMarkers.Clear();

        // Find and create markers for tracked objects
        foreach (string tag in trackedTags)
        {
            GameObject[] taggedObjects = GameObject.FindGameObjectsWithTag(tag);
            
            foreach (GameObject obj in taggedObjects)
            {
                float distance = Vector3.Distance(playerCamera.position, obj.transform.position);
                
                // Only show if within max distance
                if (distance <= maxMarkerDistance)
                {
                    CreateMarker(obj, distance);
                }
            }
        }
    }

    /// <summary>
    /// Create a marker for a tracked object
    /// </summary>
    private void CreateMarker(GameObject trackedObject, float distance)
    {
        if (markerPrefab == null || markersContainer == null) return;

        // Calculate angle to object
        Vector3 directionToObject = trackedObject.transform.position - playerCamera.position;
        directionToObject.y = 0; // Project to horizontal plane
        
        float angleToObject = Vector3.SignedAngle(playerCamera.forward, directionToObject, Vector3.up);
        angleToObject = (angleToObject + 360f) % 360f;

        // Calculate offset
        float offset = GetAngularOffset(angleToObject);

        // Only create if visible on compass
        if (Mathf.Abs(offset) <= compassWidth / 2f + 100f)
        {
            GameObject marker = Instantiate(markerPrefab, markersContainer);
            RectTransform markerRect = marker.GetComponent<RectTransform>();
            markerRect.anchoredPosition = new Vector2(offset, 0);

            // Update marker info
            CompassMarker markerComponent = marker.GetComponent<CompassMarker>();
            if (markerComponent != null)
            {
                markerComponent.SetMarkerInfo(trackedObject.name, Mathf.RoundToInt(distance), trackedObject.tag);
            }

            activeMarkers.Add(trackedObject, markerComponent);
        }
    }

    /// <summary>
    /// Calculate angular offset with proper wrapping for continuous rotation
    /// </summary>
    private float GetAngularOffset(float targetAngle)
    {
        float diff = targetAngle - currentRotation;
        
        // Find shortest angular distance
        while (diff > 180f) diff -= 360f;
        while (diff < -180f) diff += 360f;
        
        return diff * degreeSpacing;
    }

    /// <summary>
    /// Get cardinal direction letter for a degree value
    /// </summary>
    private string GetCardinalDirection(int degree)
    {
        switch (degree)
        {
            case 0: return "N";
            case 90: return "E";
            case 180: return "S";
            case 270: return "W";
            default: return "";
        }
    }

    /// <summary>
    /// Add a custom tag to track
    /// </summary>
    public void AddTrackedTag(string tag)
    {
        if (!trackedTags.Contains(tag))
        {
            System.Array.Resize(ref trackedTags, trackedTags.Length + 1);
            trackedTags[trackedTags.Length - 1] = tag;
        }
    }

    /// <summary>
    /// Remove a tracked tag
    /// </summary>
    public void RemoveTrackedTag(string tag)
    {
        trackedTags = trackedTags.Where(t => t != tag).ToArray();
    }
}
