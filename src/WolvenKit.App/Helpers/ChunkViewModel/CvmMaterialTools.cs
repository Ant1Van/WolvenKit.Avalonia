using WolvenKit.App.ViewModels.Shell;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.Helpers;

public class CvmMaterialTools
{
    public static bool HasPreloadMaterials(ChunkViewModel cvm) =>
        cvm.GetRootModel() is { ResolvedData: CMesh mesh } && HasPreloadMaterials(mesh);

    private static bool HasPreloadMaterials(CMesh mesh) =>
        mesh.PreloadExternalMaterials.Count > 0 || mesh.PreloadLocalMaterialInstances.Count > 0;

}
