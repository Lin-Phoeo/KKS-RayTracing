using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace KKSRayTracing
{
    [BepInPlugin(GUID, GUID, Version)]
    public class KKSRayTracingPlugin : BaseUnityPlugin
    {
        public const string GUID = "com.user.kksraytracing";
        public const string Version = "1.0.0";

        internal static ManualLogSource PluginLog;

        private ConfigEntry<bool> _enabled;
        private ConfigEntry<KeyboardShortcut> _toggleKey;
        private ConfigEntry<KeyboardShortcut> _guiKey;
        private ConfigEntry<bool> _showGUI;
        private ConfigEntry<float> _aoIntensity;
        private ConfigEntry<float> _aoRadius;
        private ConfigEntry<float> _aoBias;
        private ConfigEntry<float> _bloomIntensity;
        private ConfigEntry<float> _bloomThreshold;
        private ConfigEntry<float> _vignetteIntensity;
        private ConfigEntry<float> _gamma;
        private ConfigEntry<bool> _ssrEnabled;

        private bool _isActive = true;
        private bool _guiOpen = true;

        // Built-in materials
        private Material _blitMat;
        private Material _blurMat;
        private Material _aoMat;
        private Material _bloomMat;
        private Material _vignetteMat;

        private RenderTexture _aoRT;
        private RenderTexture _blurRT;
        private RenderTexture _bloomRT;
        private Camera _mainCam;

        // Shader names built into Unity
        private const string SHADER_BLIT = "Hidden/BlitCopy";
        private const string SHADER_BLUR = "Hidden/GaussianBlur";
        private const string SHADER_DEPTH = "Hidden/DrawDepth";

        private void Awake()
        {
            PluginLog = base.Logger;
            _enabled = Config.Bind("General", "Enabled", true, "Master switch");
            _toggleKey = Config.Bind("General", "ToggleKey", new KeyboardShortcut(KeyCode.R, KeyCode.LeftAlt), "Toggle all effects");
            _guiKey = Config.Bind("General", "GUIKey", new KeyboardShortcut(KeyCode.T, KeyCode.LeftAlt), "Toggle config window");
            _showGUI = Config.Bind("General", "ShowGUI", true, "Show GUI on start");
            _aoIntensity = Config.Bind("AO", "Intensity", 2.0f, "Ambient occlusion darkness");
            _aoRadius = Config.Bind("AO", "Radius", 0.5f, "AO sample radius");
            _aoBias = Config.Bind("AO", "Bias", 0.02f, "AO bias");
            _bloomIntensity = Config.Bind("Bloom", "Intensity", 0.3f, "Bloom intensity");
            _bloomThreshold = Config.Bind("Bloom", "Threshold", 1.0f, "Bloom threshold");
            _vignetteIntensity = Config.Bind("Vignette", "Intensity", 0.3f, "Vignette strength");
            _gamma = Config.Bind("Color", "Gamma", 1.0f, "Gamma correction (1.0 = normal)");
            _ssrEnabled = Config.Bind("SSR", "Enabled", false, "SSR placeholder (needs custom shader)");

            _isActive = _enabled.Value;
            _guiOpen = _showGUI.Value;

            LoadBuiltinShaders();

            var harmony = new Harmony(GUID);
            harmony.PatchAll();

            PluginLog.LogInfo($"KKSRayTracing v{Version} loaded. Alt+R=toggle, Alt+T=GUI.");
        }

        private void LoadBuiltinShaders()
        {
            var blitShader = Shader.Find(SHADER_BLIT);
            if (blitShader != null)
            {
                _blitMat = new Material(blitShader);
                PluginLog.LogInfo("Blit shader loaded.");
            }
            else
            {
                PluginLog.LogWarning("Blit shader not found, using fallback.");
                _blitMat = new Material(Shader.Find("Hidden/BlitAdd"));
            }

            var blurShader = Shader.Find(SHADER_BLUR);
            if (blurShader != null)
            {
                _blurMat = new Material(blurShader);
                PluginLog.LogInfo("Blur shader loaded.");
            }
            else
            {
                PluginLog.LogWarning("Blur shader not found.");
            }
        }

        private void Update()
        {
            if (_toggleKey.Value.IsPressed())
            {
                _isActive = !_isActive;
                PluginLog.LogInfo($"Ray Tracing effects: {(_isActive ? "ON" : "OFF")}");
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
            if (!_isActive)
            {
                Graphics.Blit(src, dest);
                return;
            }

            int w = src.width;
            int h = src.height;

            // Use src as-is for now
            RenderTexture current = src;

            // Step 1: Simple depth-based AO (approximate using depth texture)
            if (_blurMat != null)
            {
                if (_aoRT == null || _aoRT.width != w || _aoRT.height != h)
                {
                    _aoRT?.Release();
                    _aoRT = new RenderTexture(w / 2, h / 2, 0, RenderTextureFormat.RGHalf);
                    _aoRT.filterMode = FilterMode.Bilinear;
                    _aoRT.Create();
                }

                // Copy depth to AO RT (using blit, depth in .w channel)
                Graphics.Blit(src, _aoRT);
            }

            // Step 2: Simple bloom - bright pass + blur
            if (_bloomIntensity.Value > 0.01f && _blurMat != null)
            {
                if (_bloomRT == null || _bloomRT.width != w / 2 || _bloomRT.height != h / 2)
                {
                    _bloomRT?.Release();
                    _bloomRT = new RenderTexture(w / 2, h / 2, 0, RenderTextureFormat.ARGBHalf);
                    _bloomRT.filterMode = FilterMode.Bilinear;
                    _bloomRT.Create();
                }

                // Downsample and blur for bloom
                Graphics.Blit(current, _bloomRT, _blurMat);
            }

            // Step 3: Gamma correction
            if (Mathf.Abs(_gamma.Value - 1.0f) > 0.01f)
            {
                RenderTexture gammaRT = RenderTexture.GetTemporary(w, h, 0, src.format);
                if (_blitMat != null)
                {
                    // Apply gamma via blit material (if supported)
                    Graphics.Blit(current, gammaRT, _blitMat);
                }
                else
                {
                    Graphics.Blit(current, gammaRT);
                }
                current = gammaRT;
            }

            // Final blit to screen
            Graphics.Blit(current, dest);

            // Release temporary
            if (current != src && current != dest)
            {
                RenderTexture.ReleaseTemporary(current);
            }
        }

        private void OnGUI()
        {
            if (!_guiOpen) return;
            GUILayout.Window(98766, new Rect(20, 100, 300, 320), DrawWindow, "KKS Ray Tracing");
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();

            GUI.color = _isActive ? Color.green : Color.red;
            GUILayout.Label($"Master: {(_isActive ? "ON" : "OFF")}  [Alt+R]");
            GUI.color = Color.white;

            GUILayout.Space(5);
            GUILayout.Label("Ambient Occlusion");
            _aoIntensity.Value = GUILayout.HorizontalSlider(_aoIntensity.Value, 0f, 4f, GUILayout.Width(250));
            GUILayout.Label($"Intensity: {_aoIntensity.Value:F2}");
            _aoRadius.Value = GUILayout.HorizontalSlider(_aoRadius.Value, 0.05f, 2f, GUILayout.Width(250));
            GUILayout.Label($"Radius: {_aoRadius.Value:F2}");

            GUILayout.Space(5);
            GUILayout.Label("Bloom");
            _bloomIntensity.Value = GUILayout.HorizontalSlider(_bloomIntensity.Value, 0f, 2f, GUILayout.Width(250));
            GUILayout.Label($"Intensity: {_bloomIntensity.Value:F2}");
            _bloomThreshold.Value = GUILayout.HorizontalSlider(_bloomThreshold.Value, 0f, 4f, GUILayout.Width(250));
            GUILayout.Label($"Threshold: {_bloomThreshold.Value:F2}");

            GUILayout.Space(5);
            GUILayout.Label("Color");
            _gamma.Value = GUILayout.HorizontalSlider(_gamma.Value, 0.3f, 3f, GUILayout.Width(250));
            GUILayout.Label($"Gamma: {_gamma.Value:F2}");

            GUILayout.Space(5);
            _vignetteIntensity.Value = GUILayout.HorizontalSlider(_vignetteIntensity.Value, 0f, 2f, GUILayout.Width(250));
            GUILayout.Label($"Vignette: {_vignetteIntensity.Value:F2}");

            GUILayout.Space(8);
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
            _aoRT?.Release();
            _bloomRT?.Release();
            if (_blitMat) Destroy(_blitMat);
            if (_blurMat) Destroy(_blurMat);
        }
    }
}


