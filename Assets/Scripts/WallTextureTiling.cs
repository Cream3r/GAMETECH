using UnityEngine;

/// <summary>
/// Keeps the brick texture the same size on walls/floors of any length,
/// so a short wall doesn't get tiny squashed bricks.
/// Uses a MaterialPropertyBlock, so the shared material is not changed.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(Renderer))]
public class WallTextureTiling : MonoBehaviour
{
    public enum Mode { Wall, Floor }

    [Tooltip("Wall = tiles along length (X) and height (Y). Floor = tiles along X and Z.")]
    public Mode mode = Mode.Wall;
    [Tooltip("How many texture repeats per meter.")]
    public Vector2 tilesPerMeter = Vector2.one;

    static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");
    static readonly int MainTexST = Shader.PropertyToID("_MainTex_ST");
    MaterialPropertyBlock block;

    void OnEnable() => Apply();
    void OnValidate() => Apply();

    public void Apply()
    {
        Renderer r = GetComponent<Renderer>();
        if (r == null) return;
        block ??= new MaterialPropertyBlock();

        Vector3 s = transform.lossyScale;
        float u = Mathf.Abs(s.x) * tilesPerMeter.x;
        float v = (mode == Mode.Wall ? Mathf.Abs(s.y) : Mathf.Abs(s.z)) * tilesPerMeter.y;
        Vector4 st = new Vector4(u, v, 0f, 0f);

        r.GetPropertyBlock(block);
        block.SetVector(BaseMapST, st);
        block.SetVector(MainTexST, st);
        r.SetPropertyBlock(block);
    }
}
