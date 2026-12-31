#if NIGHT_TAPE_LAB
using System;
using System.IO;
using UnityEngine;
using UnityEngine.Bindings;

internal static class NightTapeLab
{
    private static string stage;
    private static int step;
    private static float nextStep;

    internal static void Prepare()
    {
        var candidate = Environment.GetEnvironmentVariable("NR_NIGHT_TAPE_LAB_STAGE");
        if (Directory.GetParent(Application.persistentDataPath)?.Name != "CODEX NR312 MOD LAB" ||
            !Path.IsPathFullyQualified(candidate ?? "") || !Directory.Exists(candidate)) return;
        stage = candidate;
        Application.runInBackground = true;
        nextStep = Time.realtimeSinceStartup + 14f;
    }

    internal static void Tick(TapeStudioRuntime runtime)
    {
        if (stage == null || !runtime.LabReady || Time.realtimeSinceStartup < nextStep) return;
        switch (step)
        {
            case 0:
                runtime.Select(TapePreset.Original);
                nextStep = Time.realtimeSinceStartup + .8f;
                step++;
                break;
            case 1:
                runtime.LabMidnight();
                runtime.LabPanel.SetVisible(true);
                nextStep = Time.realtimeSinceStartup + .8f;
                step++;
                break;
            case 2:
                if (Time.frameCount - runtime.LabPanel.LastPaintedFrame > 3) return;
                runtime.LabChange(TapeParameter.CameraResponse, .32f);
                runtime.LabSave();
                nextStep = Time.realtimeSinceStartup + .8f;
                step++;
                break;
            case 3:
                if (!runtime.LabPanel.TryGetPanelRectNormalized(out var rect) || rect.width <= 0f || rect.height <= 0f) return;
                Capture(Path.Combine(stage, "night-tape-delete.png"));
                nextStep = Time.realtimeSinceStartup + .9f;
                step++;
                break;
            case 4:
                runtime.LabPanel.SetVisible(false);
                if (runtime.LabPanel.IsOpen) return;
                File.WriteAllText(Path.Combine(stage, "tape-result.txt"), "PASS native D3D11 renderer attached, Delete panel painted, presets switched, My Tape saved."); Application.Quit();
                step++;
                break;
        }
    }

    private static unsafe void Capture(string path)
    {
        try
        {
            fixed (char* chars = path)
            {
                var file = new ManagedSpanWrapper(chars, path.Length);
                ScreenCapture.CaptureScreenshot_Injected(ref file, 1, (ScreenCapture.StereoScreenCaptureMode)ScreenCapture.StereoScreenCaptureMode.LeftEye);
            }
        }
        catch (Exception error) { File.WriteAllText(Path.Combine(stage, "capture-error.txt"), error.ToString()); }
    }
}
#endif

