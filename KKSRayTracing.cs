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
        public const string Version = "1.1.1";

        internal static ManualLogSource Log;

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
        private bool _initialized;
        private AssetBundle _bundle;
        private Shader _gtaoShader;
        private Shader _ssrShader;
        private Material _gtaoMat;
        private Material _ssrMat;
        private RenderTexture _gtaoRT;
        private RenderTexture _ssrRT;
        private string _shaderStatus = "Not initialized";

        private void Awake()
        {
            try
            {
                Log = base.Logger;
                Log.LogInfo($"KKSRayTracing v{Version} Awake start");

                _enabled = Config.Bind("General", "Enabled", true, "Master switch");
                _toggleKey = Config.Bind("General", "ToggleKey", new KeyboardShortcut(KeyCode.R, KeyCode.LeftAlt), "Alt+R");
                _guiKey = Config.Bind("General", "GUIKey", new KeyboardShortcut(KeyCode.T, KeyCode.LeftAlt), "Alt+T");
                _ssrEnabled = Config.Bind("SSR", "Enabled", true, "SSR");
                _ssrIntensity = Config.Bind("SSR", "Intensity", 0.8f, "Intensity");
                _ssrRayLength = Config.Bind("SSR", "RayLength", 2.0f, "Ray length");
                _ssrSteps = Config.Bind("SSR", "Steps", 32, "Steps");
                _gtaoEnabled = Config.Bind("GTAO", "Enabled", true, "GTAO");
                _gtaoIntensity = Config.Bind("GTAO", "Intensity", 1.5f, "Intensity");
                _gtaoRadius = Config.Bind("GTAO", "Radius", 0.5f, "Radius");

                _isActive = _enabled.Value;

                var harmony = new Harmony(GUID);
                harmony.PatchAll();

                Log.LogInfo("Awake complete. Waiting for Start...");
            }
            catch (Exception e)
            {
                Log.LogError($"Awake failed: {e}");
            }
        }

        private void Start()
        {
            try
            {
                LoadShaders();
                _initialized = true;
                Log.LogInfo("Start complete. Alt+R=toggle, Alt+T=GUI.");
            }
            catch (Exception e)
            {
                Log.LogError($"Start failed: {e}");
                _shaderStatus = $"Start exception: {e.Message}";
            }
        }

        private void LoadShaders()
        {
            try
            {
                string pluginDir = Path.Combine(Paths.BepInExRootPath, "plugins");
                string bundlePath = Path.Combine(pluginDir, "kksraytracing");
                Log.LogInfo($"Looking for bundle: {bundlePath}");

                if (!File.Exists(bundlePath))
                {
                    _shaderStatus = "Bundle not found at " + bundlePath;
                    Log.LogError(_shaderStatus);
                    return;
                }

                _bundle = AssetBundle.LoadFromFile(bundlePath);
                if (_bundle == null)
                {
                    _shaderStatus = "AssetBundle.LoadFromFile returned null";
                    Log.LogError(_shaderStatus);
                    return;
                }

                string[] allNames = _bundle.GetAllAssetNames();
                Log.LogInfo($"Bundle contains: {string.Join(", ", allNames)}");

                _gtaoShader = _bundle.LoadAsset<Shader>("Assets/Shaders/KKSRayTracingGTAO.shader");
                _ssrShader = _bundle.LoadAsset<Shader>("Assets/Shaders/KKSRayTracingSSR.shader");

                if (_gtaoShader != null && _gtaoShader.isSupported)
                {
                    _gtaoMat = new Material(_gtaoShader);
                    Log.LogInfo("GTAO shader OK");
                }
                else
                {
                    Log.LogWarning("GTAO shader null or unsupported");
                }

                if (_ssrShader != null && _ssrShader.isSupported)
                {
                    _ssrMat = new Material(_ssrShader);
                    Log.LogInfo("SSR shader OK");
                }
                else
                {
                    Log.LogWarning("SSR shader null or unsupported");
                }

                _shaderStatus = (_gtaoMat != null || _ssrMat != null) ? "OK" : "No shaders loaded";
            }
            catch (Exception e)
            {
                _shaderStatus = $"Exception: {e.Message}";
                Log.LogError($"LoadShaders exception: {e}");
            }
        }

        private void Update()
        {
            try
            {
                if (_toggleKey.Value.IsPressed())
                {
                    _isActive = !_isActive;
                    Log.LogInfo($"RT: {(_isActive ? "ON" : "OFF")}");
                }
                if (_guiKey.Value.IsPressed())
                {
                    _guiOpen = !_guiOpen;
                }
            }
            catch { }
        }

        private void OnPreRender()
        {
            if (!_isActive || !_initialized) return;
            try
            {
                var cam = Camera.main;
                if (cam != null)
                    cam.depthTextureMode |= DepthTextureMode.DepthNormals;
            }
            catch { }
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dest)
        {
            try
            {
                if (!_isActive || !_initialized || (_gtaoMat == null && _ssrMat == null))
                {
                    Graphics.Blit(src, dest);
                    return;
                }

                int w = src.width;
                int h = src.height;
                RenderTexture current = src;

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
            catch
            {
                Graphics.Blit(src, dest);
            }
        }

        private void OnGUI()
        {
            try
            {
                if (!_guiOpen) return;
                GUILayout.Window(98768, new Rect(20, 100, 300, 360), DrawWindow, "KKS Ray Tracing");
            }
            catch { }
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();
            GUI.color = _isActive ? Color.green : Color.red;
            GUILayout.Label($"Master: {(_isActive ? "ON" : "OFF")}  [Alt+R]");
            GUI.color = Color.white;
            GUILayout.Label($"Shaders: {_shaderStatus}");
            GUILayout.Space(5);
            GUILayout.Label("--- GTAO ---");
            _gtaoEnabled.Value = GUILayout.Toggle(_gtaoEnabled.Value, "Enable");
            _gtaoIntensity.Value = GUILayout.HorizontalSlider(_gtaoIntensity.Value, 0f, 4f, GUILayout.Width(250));
            GUILayout.Label($"Intensity: {_gtaoIntensity.Value:F2}");
            _gtaoRadius.Value = GUILayout.HorizontalSlider(_gtaoRadius.Value, 0.05f, 2f, GUILayout.Width(250));
            GUILayout.Label($"Radius: {_gtaoRadius.Value:F2}");
            GUILayout.Space(5);
            GUILayout.Label("--- SSR ---");
            _ssrEnabled.Value = GUILayout.Toggle(_ssrEnabled.Value, "Enable");
            _ssrIntensity.Value = GUILayout.HorizontalSlider(_ssrIntensity.Value, 0f, 2f, GUILayout.Width(250));
            GUILayout.Label($"Intensity: {_ssrIntensity.Value:F2}");
            _ssrRayLength.Value = GUILayout.HorizontalSlider(_ssrRayLength.Value, 0.1f, 10f, GUILayout.Width(250));
            GUILayout.Label($"Ray: {_ssrRayLength.Value:F1}");
            _ssrSteps.Value = (int)GUILayout.HorizontalSlider(_ssrSteps.Value, 8, 128, GUILayout.Width(250));
            GUILayout.Label($"Steps: {_ssrSteps.Value}");
            GUILayout.Space(5);
            if (GUILayout.Button("Save Config")) Config.Save();
            GUILayout.Label("[Alt+T] toggle GUI");
            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private void OnDestroy()
        {
            try
            {
                if (_gtaoRT) _gtaoRT.Release();
                if (_ssrRT) _ssrRT.Release();
                if (_gtaoMat) Destroy(_gtaoMat);
                if (_ssrMat) Destroy(_ssrMat);
                if (_bundle) _bundle.Unload(true);
            }
            catch { }
        }
    }
}
