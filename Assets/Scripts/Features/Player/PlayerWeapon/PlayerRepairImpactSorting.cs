using UnityEngine;
using UnityEngine.Rendering;

/// <summary>불꽃 수명 동안 도구와 회전 포신의 최신 월드 정렬보다 앞에 표시합니다.</summary>
[DefaultExecutionOrder(32700)]
public sealed class PlayerRepairImpactSorting : MonoBehaviour
{
    private Transform _target, _tool;
    private SortingGroup _group;
    private Renderer[] _renderers;
    private int _layer, _order;
    public void Bind(Transform target, Transform tool, int layer, int order)
    {
        _target = target; _tool = tool; _layer = layer; _order = order;
        _group = GetComponent<SortingGroup>();
        if (_group == null) _group = gameObject.AddComponent<SortingGroup>();
        _group.sortAtRoot = true;
        _renderers = GetComponentsInChildren<Renderer>(true);
        Refresh();
    }
    private void LateUpdate() => Refresh();
    public void Refresh()
    {
        if (_group == null) return;
        int layer = _layer, order = _order - 1;
        Include(_target); Include(_tool);
        _layer = layer; _order = Mathf.Min(short.MaxValue, Mathf.Max(_order, order + 1));
        _group.sortingLayerID = _layer; _group.sortingOrder = _order;
        foreach (var renderer in _renderers)
            if (renderer != null) { renderer.sortingLayerID = _layer; renderer.sortingOrder = _order; }

        void Compare(int candidateLayer, int candidateOrder)
        {
            int value = SortingLayer.GetLayerValueFromID(candidateLayer), current = SortingLayer.GetLayerValueFromID(layer);
            if (value > current || value == current && candidateOrder > order) { layer = candidateLayer; order = candidateOrder; }
        }
        void Include(Transform root)
        {
            if (root == null) return;
            for (var parent = root; parent != null; parent = parent.parent)
            {
                var group = parent.GetComponent<SortingGroup>();
                if (group != null && group.isActiveAndEnabled) Compare(group.sortingLayerID, group.sortingOrder);
            }
            foreach (var part in root.GetComponentsInChildren<SortingGroup>())
                if (part.isActiveAndEnabled) Compare(part.sortingLayerID, part.sortingOrder);
            foreach (var part in root.GetComponentsInChildren<SpriteRenderer>())
                if (part.enabled) Compare(part.sortingLayerID, part.sortingOrder);
        }
    }
}
