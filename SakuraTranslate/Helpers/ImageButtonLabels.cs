using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using SimpleJSON;
using XUnity.AutoTranslator.Plugin.Core;
using XUnity.Common.Logging;

namespace SakuraTranslate.Helpers
{
    // No texture extraction or replacement. An explicit object and sprite pair is required.
    internal static class ImageButtonLabels
    {
        private static readonly Regex Invalid = new Regex(@"[\x00-\x1f<>|=]");
        private static bool Valid(string value, int limit) => !string.IsNullOrEmpty(value) &&
            value.Length <= limit && value == value.Trim() && !Invalid.IsMatch(value);

        internal static Dictionary<string, string> Parse(string raw)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(raw)) return map;
            if (raw.Length > 16384) throw new FormatException();
            var entries = JSON.Parse(raw);
            if (entries == null || !entries.IsObject || entries.Count > 64) throw new FormatException();
            foreach (var entry in entries)
            {
                string[] names = entry.Key.Split('|');
                if (names.Length != 2 || !Valid(names[0], 96) || !Valid(names[1], 96) ||
                    !entry.Value.IsString || !Valid(entry.Value.Value, 40)) throw new FormatException();
                map.Add(entry.Key, entry.Value.Value);
            }
            return map;
        }

        internal static string Match(Dictionary<string, string> map, string button, string sprite)
        {
            if (!Valid(button, 96) || !Valid(sprite, 96)) return null;
            string label;
            return map.TryGetValue(button + "|" + sprite, out label) ? label : null;
        }

        internal static void Configure(string raw)
        {
#if NETFRAMEWORK
            Unsubscribe();
#endif
            if (string.IsNullOrEmpty(raw)) return;
            Dictionary<string, string> rules;
            try { rules = Parse(raw); }
            catch (Exception)
            {
                XuaLogger.AutoTranslator.Warn("Sakura: Image button labels invalid. Check ImageButtonLabels.");
                return;
            }
            if (rules.Count == 0) return;
#if NETFRAMEWORK
            try
            {
                // Delay view construction until Unity draws its first canvas. At endpoint
                // initialization the XUnity host's MonoBehaviour may not be ready yet.
                var canvas = Unity("Canvas", "UIModule");
                render = canvas.GetEvent("preWillRenderCanvases") ?? canvas.GetEvent("willRenderCanvases");
                if (render == null) throw new MissingMemberException();
                handler = Delegate.CreateDelegate(render.EventHandlerType,
                    typeof(ImageButtonLabels).GetMethod("Draw", BindingFlags.Static | BindingFlags.NonPublic));
                labels = rules;
                next = DateTime.MinValue;
                render.AddEventHandler(null, handler);
            }
            catch (Exception e) { Report(e); Unsubscribe(); }
#else
            XuaLogger.AutoTranslator.Warn("Sakura: Image button labels unavailable. Requires Mono.");
#endif
        }

#if NETFRAMEWORK
        private static EventInfo render;
        private static Delegate handler;
        private static View view;
        private static DateTime next;
        private static Dictionary<string, string> labels;

        private static void Report(Exception e)
        {
            var cause = e.GetBaseException();
            string at = cause.TargetSite == null ? "" : " at " + cause.TargetSite.Name;
            XuaLogger.AutoTranslator.Warn("Sakura: Image button labels unavailable (" +
                cause.GetType().Name + at + "). Text translation remains active.");
        }

        private static void Unsubscribe()
        {
            try
            {
                if (handler != null) render.RemoveEventHandler(null, handler);
                if (view != null) view.Clear();
            }
            catch (Exception e) { Report(e); }
            handler = null;
            render = null;
            labels = null;
            view = null;
        }

        private static void Draw()
        {
            var now = DateTime.UtcNow;
            if (now < next || labels == null) return;
            next = now.AddMilliseconds(650);
            try
            {
                if (view == null) view = new View(labels.Keys);
                view.Refresh(labels);
            }
            catch (Exception e) { Report(e); Unsubscribe(); }
        }

        private static Type Unity(string name, string module)
        {
            return Type.GetType("UnityEngine." + name + ", UnityEngine." + module, false)
                ?? Type.GetType("UnityEngine." + name + ", UnityEngine", true);
        }

        // Late binding keeps this optional for stripped players, old Unity versions and non-UGUI games.
        private sealed class View
        {
            private readonly Type button = Unity("UI.Button", "UI");
            private readonly Type image = Unity("UI.Image", "UI");
            private readonly Type text = Unity("UI.Text", "UI");
            private readonly Type rect = Unity("RectTransform", "CoreModule");
            private readonly Type gameObject = Unity("GameObject", "CoreModule");
            private readonly Type vector = Unity("Vector2", "CoreModule");
            private readonly Type color = Unity("Color", "CoreModule");
            private readonly Type font = Unity("Font", "TextRenderingModule");
            private readonly Type tmp = Type.GetType("TMPro.TMP_Text, Unity.TextMeshPro", false);
            private readonly MethodInfo destroy = Unity("Object", "CoreModule").GetMethod("Destroy",
                new[] { Unity("Object", "CoreModule") });
            private readonly PropertyInfo selectable;
            private sealed class Panel
            {
                internal object Root, Graphic, Caption;
                internal string Text;
                internal bool? Enabled;
            }

            private readonly HashSet<string> targets = new HashSet<string>(StringComparer.Ordinal);
            private readonly Dictionary<object, Panel> panels = new Dictionary<object, Panel>();
            private readonly MethodInfo children;
            private readonly MethodInfo interactable;
            private object face;

            internal View(IEnumerable<string> keys)
            {
                foreach (string key in keys) targets.Add(key.Split('|')[0]);
                children = gameObject.GetMethod("GetComponentsInChildren", new[] { typeof(Type), typeof(bool) });
                interactable = button.GetMethod("IsInteractable", Type.EmptyTypes);
                var type = Unity("UI.Selectable", "UI");
                selectable = type.GetProperty("allSelectablesArray") ?? type.GetProperty("allSelectables");
                if (selectable == null) throw new MissingMemberException();
            }

            private static bool Alive(object obj) => obj != null && !obj.Equals(null);
            private static object Get(object obj, string name) =>
                obj.GetType().GetProperty(name).GetValue(obj, null);
            private static void Set(object obj, string name, object value) =>
                obj.GetType().GetProperty(name).SetValue(obj, value, null);

            private object Add(object go, Type type) =>
                gameObject.GetMethod("AddComponent", new[] { typeof(Type) }).Invoke(go, new object[] { type });

            private bool HasText(object go, Type type, object own)
            {
                if (type == null) return false;
                foreach (var caption in (IEnumerable)children.Invoke(go, new object[] { type, true }))
                    if (Alive(caption) && !caption.Equals(own)) return true;
                return false;
            }

            private void Remove(object panel)
            {
                if (Alive(panel)) destroy.Invoke(null, new[] { panel });
            }

            internal void Clear()
            {
                foreach (var panel in panels.Values) Remove(panel.Root);
                panels.Clear();
                Remove(face);
            }

            private object Layer(object parent, string name)
            {
                object go = Activator.CreateInstance(gameObject, new object[] { name, new[] { rect } });
                try
                {
                    var transform = Get(go, "transform");
                    transform.GetType().GetMethod("SetParent", new[] { Unity("Transform", "CoreModule"), typeof(bool) })
                        .Invoke(transform, new[] { parent, (object)false });
                    var zero = Activator.CreateInstance(vector, 0f, 0f);
                    Set(transform, "anchorMin", zero);
                    Set(transform, "anchorMax", Activator.CreateInstance(vector, 1f, 1f));
                    Set(transform, "offsetMin", zero);
                    Set(transform, "offsetMax", zero);
                    Set(Add(go, Unity("UI.LayoutElement", "UI")), "ignoreLayout", true);
                    return go;
                }
                catch { Remove(go); throw; }
            }

            private Panel Create(object owner, string label)
            {
                if (!Alive(face))
                {
                    var method = font.GetMethod("CreateDynamicFontFromOSFont", new[] { typeof(string[]), typeof(int) });
                    var names = new[] { "Microsoft YaHei", "Microsoft JhengHei", "SimHei", "Noto Sans CJK SC", "PingFang SC" };
                    face = method.Invoke(null, new object[] { names, 56 });
                    if (!Alive(face)) throw new InvalidOperationException();
                }
                var root = Layer(Get(owner, "transform"), "Sakura Button Label");
                try
                {
                    var panel = Add(root, image);
                    Set(panel, "raycastTarget", false);
                    Set(panel, "color", Activator.CreateInstance(color, .07f, .12f, .19f, 1f));
                    var content = Add(Layer(Get(root, "transform"), "Caption"), text);
                    AutoTranslator.Default.IgnoreTextComponent(content);
                    Set(content, "raycastTarget", false);
                    Set(content, "font", face);
                    Set(content, "supportRichText", false);
                    Set(content, "alignment", Enum.Parse(text.GetProperty("alignment").PropertyType, "MiddleCenter"));
                    Set(content, "resizeTextForBestFit", true);
                    Set(content, "resizeTextMinSize", 8);
                    Set(content, "resizeTextMaxSize", 56);
                    Set(content, "text", label);
                    return new Panel { Root = root, Graphic = owner, Caption = content, Text = label };
                }
                catch { Remove(root); throw; }
            }

            internal void Refresh(Dictionary<string, string> rules)
            {
                var active = new HashSet<object>();
                int count = 0;
                foreach (var item in (IEnumerable)selectable.GetValue(null, null))
                {
                    if (!Alive(item) || !button.IsInstanceOfType(item)) continue;
                    string name = (string)Get(item, "name");
                    if (!targets.Contains(name)) continue;
                    var graphic = Get(item, "targetGraphic");
                    if (!Alive(graphic) || !image.IsInstanceOfType(graphic)) continue;
                    var sprite = Get(graphic, "sprite");
                    if (!Alive(sprite)) continue;
                    var label = Match(rules, name, (string)Get(sprite, "name"));
                    if (label == null) continue;
                    Panel panel;
                    if (!panels.TryGetValue(item, out panel) || !Alive(panel.Root)) panel = null;
                    var go = Get(item, "gameObject");
                    if (HasText(go, text, panel?.Caption) || HasText(go, tmp, null)) continue;
                    if (panel != null && (!graphic.Equals(panel.Graphic) || !Alive(panel.Caption))) continue;
                    active.Add(item);
                    if (panel == null)
                    {
                        panel = panels[item] = Create(graphic, label);
                        ++count;
                    }
                    if (panel.Text != label)
                    {
                        Set(panel.Caption, "text", label);
                        panel.Text = label;
                    }
                    bool enabled = (bool)interactable.Invoke(item, null);
                    if (panel.Enabled != enabled)
                    {
                        Set(panel.Caption, "color", enabled ? Activator.CreateInstance(color, 1f, 1f, 1f, 1f) :
                            Activator.CreateInstance(color, .65f, .71f, .78f, 1f));
                        panel.Enabled = enabled;
                    }
                }
                foreach (var item in new List<object>(panels.Keys))
                {
                    if (active.Contains(item)) continue;
                    Remove(panels[item].Root);
                    panels.Remove(item);
                }
                if (count != 0) XuaLogger.AutoTranslator.Info("Sakura: Image button labels applied: " + count);
            }
        }
#endif
    }
}
