using System.Linq;
using WolvenKit.RED4.Types;

namespace WolvenKit.Modkit.RED4.Tools;

public class MeshTools
{
    public static (int numLodLevels, int numSubmeshesPerLod) GetLodInfo(CMesh mesh)
    {
        var numLodLevels = 1;

        var numSubmeshesPerLod = mesh.Appearances
            .Select((app) => app.GetValue()).OfType<meshMeshAppearance>()
            .Select((app) => app.ChunkMaterials?.Count ?? 0)
            .Append(0) // prevent exception if the list is empty
            .Max();
        try
        {
            if (mesh.RenderResourceBlob.Chunk is rendRenderMeshBlob blob)
            {
                var lodCounts = blob.Header.RenderChunkInfos
                    .GroupBy(info => info.LodMask)
                    .ToDictionary(group => group.Key, group => group.Count());

                if (lodCounts.Keys.FirstOrDefault() is var key)
                {
                    numSubmeshesPerLod = lodCounts[key];
                }

                numLodLevels = blob.Header.RenderChunkInfos.GroupBy(info => info.LodMask).Count();
            }
        }
        catch
        {
            // do nothing
        }
        return (numLodLevels, numSubmeshesPerLod);
    }
}
