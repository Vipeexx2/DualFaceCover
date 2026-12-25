using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine.Rendering;

namespace DualFaceCover.Client;

/// <summary>
/// The game hides head gear from the first person camera by walking its own slot dictionary, which can't hold
/// our extra view. Mirror that here, otherwise the second mask could block the player's view in raid.
/// </summary>
internal static class FirstPersonVisibility
{
    public static void Apply(PlayerBody body, PlayerBody.SlotView view, EPointOfView pointOfView)
    {
        var renderers = view.Renderers;
        if (renderers == null)
        {
            return;
        }

        var firstPerson = body._isYourPlayer && pointOfView == EPointOfView.FirstPerson;
        foreach (var renderer in renderers)
        {
            if (renderer == null)
            {
                continue;
            }

            if (firstPerson && renderer.shadowCastingMode != ShadowCastingMode.Off)
            {
                renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            else if (firstPerson)
            {
                renderer.forceRenderingOff = true;
            }
            else
            {
                renderer.forceRenderingOff = false;
                if (renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                {
                    renderer.shadowCastingMode = ShadowCastingMode.On;
                }
            }
        }
    }
}

public sealed class UpdatePlayerRendersPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(PlayerBody), nameof(PlayerBody.UpdatePlayerRenders));
    }

    [PatchPostfix]
    private static void Postfix(PlayerBody __instance, EPointOfView pointOfView)
    {
        try
        {
            if (__instance != null &&
                PlayerBodyInitPatch.ExtraBodySlotViews.TryGetValue(__instance.Pointer, out var view) && view != null)
            {
                FirstPersonVisibility.Apply(__instance, view, pointOfView);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"UpdatePlayerRendersPatch error: {ex}");
        }
    }
}
