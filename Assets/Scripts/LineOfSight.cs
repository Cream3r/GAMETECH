using UnityEngine;

/// <summary>
/// Checks if nothing (walls etc.) is between two points.
/// Colliders belonging to "ignore" (e.g. the one looking) are skipped.
/// Hitting a collider that belongs to "target" counts as visible.
/// </summary>
public static class LineOfSight
{
    static readonly RaycastHit[] hits = new RaycastHit[32];

    public static bool IsClear(Vector3 from, Vector3 to, Transform ignore, Transform target, LayerMask mask)
    {
        Vector3 dir = to - from;
        float dist = dir.magnitude;
        if (dist < 0.001f) return true;

        int count = Physics.RaycastNonAlloc(from, dir / dist, hits, dist, mask, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, 0, count, HitComparer.Instance);

        for (int i = 0; i < count; i++)
        {
            Transform t = hits[i].collider.transform;
            if (ignore != null && t.IsChildOf(ignore)) continue;
            if (target != null && t.IsChildOf(target)) return true;
            return false; // something else is in the way
        }
        return true;
    }

    class HitComparer : System.Collections.Generic.IComparer<RaycastHit>
    {
        public static readonly HitComparer Instance = new HitComparer();
        public int Compare(RaycastHit a, RaycastHit b) => a.distance.CompareTo(b.distance);
    }
}
