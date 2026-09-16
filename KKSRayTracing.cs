using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace KKSRayTracing
{
    [BepInPlugin(GUID, GUID, Version)]
    public class KKSRayTracingPlugin : BaseUnityPlugin
    {
        public const string GUID = "com.user.kksraytracing";
        public const string Version = "1.1.0";

        internal static ManualLogSource PluginLog;

        private ConfigEntry<bool> _enabled;
        private ConfigEntry<KeyboardShortcut> _toggleKey;
        private ConfigEntry<KeyboardShortcut> _guiKey;
        private ConfigEntry<bool> _ssrEnabled;
        private ConfigEntry<float> _ssrIntensity;
        private ConfigEntry<float> _ssrRayLength;
        private ConfigEntry<int> _ssrSteps;
        private ConfigEntry<bool> _gtaoEnabled;
        private ConfigEntry<float> _gtaoIntensity;
        private ConfigEntry<float> _gtaoRadius;

        private bool _isActive = true;
        private bool _guiOpen = true;
        private AssetBundle _bundle;
        private Shader _gtaoShader;
        private Shader _ssrShader;
        private Material _gtaoMat;
        private Material _ssrMat;
        private RenderTexture _gtaoRT;
        private RenderTexture _ssrRT;
        private bool _shadersLoaded;
        private string _shaderStatus = "Loading...";

        private void Awake()
        {
            PluginLog = base.Logger;

            _enabled = Config.Bind("General", "Enabled", true, "Master switch");
            _toggleKey = Config.Bind("General", "ToggleKey", new KeyboardShortcut(KeyCode.R, KeyCode.LeftAlt), "Toggle all effects (Alt+R)");
            _guiKey = Config.Bind("General", "GUIKey", new KeyboardShortcut(KeyCode.T, KeyCode.LeftAlt), "Toggle GUI (Alt+T)");
            _ssrEnabled = Config.Bind("SSR", "Enabled", true, "Screen Space Reflections");
            _ssrIntensity = Config.Bind("SSR", "Intensity", 0.8f, "Reflection strength");
            _ssrRayLength = Config.Bind("SSR", "RayLength", 2.0f, "Ray length in world units");
            _ssrSteps = Config.Bind("SSR", "Steps", 32, "Raymarching steps");
            _gtaoEnabled = Config.Bind("GTAO", "Enabled", true, "Ambient Occlusion");
            _gtaoIntensity = Config.Bind("GTAO", "Intensity", 1.5f, "AO darkness");
            _gtaoRadius = Config.Bind("GTAO", "Radius", 0.5f, "AO sample radius");

            _isActive = _enabled.Value;

            LoadBundleShaders();

            var harmony = new Harmony(GUID);
            harmony.PatchAll();

            PluginLog.LogInfo($"KKSRayTracing v{Version} loaded. Alt+R=toggle, Alt+T=GUI.");
        }

        private void LoadBundleShaders()
        {
            try
            {
                string bundlePath = Path.Combine(Paths.PluginPath, "kksraytracing");
                PluginLog.LogInfo($"Loading shader bundle: {bundlePath}");

                if (!File.Exists(bundlePath))
                {
                    _shaderStatus = $"Bundle not found: {bundlePath}";
                    PluginLog.LogError(_shaderStatus);
                    return;
                }

                _bundle = AssetBundle.LoadFromFile(bundlePath);
                if (_bundle == null)
                {
                    _shaderStatus = "Failed to load AssetBundle";
                    PluginLog.LogError(_shaderStatus);
                    return;
                }

                _gtaoShader = _bundle.LoadAsset<Shader>("Assets/Shaders/KKSRayTracingGTAO.shader");
                _ssrShader = _bundle.LoadAsset<Shader>("Assets/Shaders/KKSRayTracingSSR.shader");

                if (_gtaoShader != null && _gtaoShader.isSupported)
                {
                    _gtaoMat = new Material(_gtaoShader);
                    PluginLog.LogInfo("GTAO shader loaded.");
                }
                else
                {
                    PluginLog.LogError("GTAO shader not found in bundle or unsupported.");
                }

                if (_ssrShader != null && _ssrShader.isSupported)
                {
                    _ssrMat = new Material(_ssrShader);
                    PluginLog.LogInfo("SSR shader loaded.");
                }
                else
                {
                    PluginLog.LogError("SSR shader not found in bundle or unsupported.");
                }

                _shadersLoaded = _gtaoMat != null || _ssrMat != null;
                _shaderStatus = _shadersLoaded ? "Shaders loaded OK" : "Failed to load shaders from bundle";
            }
            catch (Exception e)
            {
                _shaderStatus = $"Exception: {e.Message}";
                PluginLog.LogError($"Shader load exception: {e}");
            }
        }

        private void Update()
        {
            if (_toggleKey.Value.IsPressed())
            {
                _isActive = !_isActive;
                PluginLog.LogInfo($"Ray Tracing: {(_isActive ? "ON" : "OFF")}");
            }
            if (_guiKey.Value.IsPressed())
            {
                _guiOpen = !_guiOpen;
            }
        }

        private void OnPreRender()
        {
            if (!_isActive) return;
            var cam = Camera.main;
            if (cam != null)
            {
                cam.depthTextureMode |= DepthTextureMode.DepthNormals;
            }
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dest)
        {
            if (!_isActive || !_shadersLoaded)
            {
                Graphics.Blit(src, dest);
                return;
            }

            int w = src.width;
            int h = src.height;
            RenderTexture current = src;

            // GTAO pass
            if (_gtaoEnabled.Value && _gtaoMat != null)
            {
                if (_gtaoRT == null || _gtaoRT.width != w || _gtaoRT.height != h)
                {
                    _gtaoRT?.Release();
                    _gtaoRT = new RenderTexture(w, h, 0, src.format);
                    _gtaoRT.Create();
                }
                _gtaoMat.SetFloat("_AOIntensity", _gtaoIntensity.Value);
                _gtaoMat.SetFloat("_AORadius", _gtaoRadius.Value);
                Graphics.Blit(current, _gtaoRT, _gtaoMat);
                current = _gtaoRT;
            }

            // SSR pass
            if (_ssrEnabled.Value && _ssrMat != null)
            {
                if (_ssrRT == null || _ssrRT.width != w || _ssrRT.height != h)
                {
                    _ssrRT?.Release();
                    _ssrRT = new RenderTexture(w, h, 0, src.format);
                    _ssrRT.Create();
                }
                var cam = Camera.main;
                if (cam != null)
                {
                    _ssrMat.SetMatrix("_Projection", cam.projectionMatrix);
                    _ssrMat.SetMatrix("_WorldToCamera", cam.worldToCameraMatrix);
                    _ssrMat.SetMatrix("_CameraToWorld", cam.cameraToWorldMatrix);
                }
                _ssrMat.SetFloat("_SSRIntensity", _ssrIntensity.Value);
                _ssrMat.SetFloat("_RayLength", _ssrRayLength.Value);
                _ssrMat.SetFloat("_StepCount", _ssrSteps.Value);
                Graphics.Blit(current, _ssrRT, _ssrMat);
                current = _ssrRT;
            }

            Graphics.Blit(current, dest);
        }

        private void OnGUI()
        {
            if (!_guiOpen) return;
            GUILayout.Window(98767, new Rect(20, 100, 300, 360), DrawWindow, "KKS Ray Tracing");
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();

            GUI.color = _isActive ? Color.green : Color.red;
            GUILayout.Label($"Master: {(_isActive ? "ON" : "OFF")}  [Alt+R]");
            GUI.color = Color.white;
            GUILayout.Label($"Shaders: {_shaderStatus}");

            GUILayout.Space(5);
            GUILayout.Label("--- GTAO (Ambient Occlusion) ---");
            _gtaoEnabled.Value = GUILayout.Toggle(_gtaoEnabled.Value, "Enable GTAO");
            _gtaoIntensity.Value = GUILayout.HorizontalSlider(_gtaoIntensity.Value, 0f, 4f, GUILayout.Width(250));
            GUILayout.Label($"Intensity: {_gtaoIntensity.Value:F2}");
            _gtaoRadius.Value = GUILayout.HorizontalSlider(_gtaoRadius.Value, 0.05f, 2f, GUILayout.Width(250));
            GUILayout.Label($"Radius: {_gtaoRadius.Value:F2}");

            GUILayout.Space(5);
            GUILayout.Label("--- SSR (Reflections) ---");
            _ssrEnabled.Value = GUILayout.Toggle(_ssrEnabled.Value, "Enable SSR");
            _ssrIntensity.Value = GUILayout.HorizontalSlider(_ssrIntensity.Value, 0f, 2f, GUILayout.Width(250));
            GUILayout.Label($"Intensity: {_ssrIntensity.Value:F2}");
            _ssrRayLength.Value = GUILayout.HorizontalSlider(_ssrRayLength.Value, 0.1f, 10f, GUILayout.Width(250));
            GUILayout.Label($"Ray Length: {_ssrRayLength.Value:F1}");
            _ssrSteps.Value = (int)GUILayout.HorizontalSlider(_ssrSteps.Value, 8, 128, GUILayout.Width(250));
            GUILayout.Label($"Steps: {_ssrSteps.Value}");

            GUILayout.Space(5);
            if (GUILayout.Button("Save Config"))
            {
                Config.Save();
            }
            GUILayout.Label("[Alt+T] toggle GUI");

            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private void OnDestroy()
        {
            _gtaoRT?.Release();
            _ssrRT?.Release();
            if (_gtaoMat) Destroy(_gtaoMat);
            if (_ssrMat) Destroy(_ssrMat);
            _bundle?.Unload(true);
        }
    }
}
