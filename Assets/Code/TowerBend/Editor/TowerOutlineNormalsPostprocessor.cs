using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Bakes a smoothed normal into UV channel 3 of every imported model, for the toon outline
/// (TowerOutline.hlsl). The outline pushes each vertex outwards along its normal. On hard-edged
/// meshes the corner vertices are split with different normals, so the pushed faces would tear
/// apart and leave gaps in the line. The smoothed normal averages all normals at one position,
/// so every copy of a corner moves the same way.
/// Meshes that already use UV3 are left alone (the outline then uses the regular normal).
/// </summary>
public class TowerOutlineNormalsPostprocessor : AssetPostprocessor
{
    /// <summary>UV channel holding the outline normal; TEXCOORD3 in TowerOutline.hlsl.</summary>
    public const int OutlineNormalChannel = 3;

    // Vertices closer than this (mesh units) count as the same position.
    private const float WeldDistance = 1e-4f;
    // Normals at one position this similar count as the same face direction and are added once,
    // so a UV seam (two copies with one normal) doesn't weigh that direction twice.
    private const float SameNormalDot = 0.9999f;

    // Bump to reimport every model when the baking changes.
    public override uint GetVersion() => 1;

    private void OnPostprocessModel(GameObject root)
    {
        foreach (var meshFilter in root.GetComponentsInChildren<MeshFilter>(true))
            Bake(meshFilter.sharedMesh);
        foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            Bake(skinned.sharedMesh);
    }

    private static void Bake(Mesh mesh)
    {
        if (mesh == null || mesh.HasVertexAttribute(VertexAttribute.TexCoord3))
            return;

        Vector3[] vertices = mesh.vertices;
        Vector3[] normals = mesh.normals;
        if (vertices.Length == 0 || normals.Length != vertices.Length)
            return;

        var groups = new Dictionary<Vector3Int, List<int>>();
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 v = vertices[i] / WeldDistance;
            var key = new Vector3Int(Mathf.RoundToInt(v.x), Mathf.RoundToInt(v.y), Mathf.RoundToInt(v.z));
            if (!groups.TryGetValue(key, out List<int> group))
            {
                group = new List<int>();
                groups.Add(key, group);
            }
            group.Add(i);
        }

        var smoothed = new List<Vector3>(new Vector3[vertices.Length]);
        var unique = new List<Vector3>();
        foreach (List<int> group in groups.Values)
        {
            unique.Clear();
            Vector3 sum = Vector3.zero;
            foreach (int index in group)
            {
                Vector3 n = normals[index];
                bool seen = false;
                foreach (Vector3 u in unique)
                {
                    if (Vector3.Dot(u, n) > SameNormalDot)
                    {
                        seen = true;
                        break;
                    }
                }
                if (seen)
                    continue;
                unique.Add(n);
                sum += n;
            }

            // Opposite normals (a two-sided sheet) cancel out; keep the vertex's own normal then.
            foreach (int index in group)
                smoothed[index] = sum.sqrMagnitude > 1e-6f ? sum.normalized : normals[index];
        }

        mesh.SetUVs(OutlineNormalChannel, smoothed);
    }
}
