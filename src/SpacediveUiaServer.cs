using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Spacedive
{
    internal sealed class JsonObj
    {
        public readonly List<KeyValuePair<string, object>> Fields = new List<KeyValuePair<string, object>>();

        public JsonObj Add(string key, object value)
        {
            Fields.Add(new KeyValuePair<string, object>(key, value));
            return this;
        }
    }

    internal static class MiniJson
    {
        public static Dictionary<string, object> ParseObject(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int idx = 0;
            SkipWs(text, ref idx);
            if (idx >= text.Length || text[idx] != '{') return null;
            object val = ParseValue(text, ref idx);
            return val as Dictionary<string, object>;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF')
                    i++;
                else
                    break;
            }
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
            char c = s[i];
            if (c == '{') return ParseDict(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't')
            {
                if (i + 4 <= s.Length && s.Substring(i, 4) == "true") { i += 4; return true; }
                throw new FormatException("Invalid literal");
            }
            if (c == 'f')
            {
                if (i + 5 <= s.Length && s.Substring(i, 5) == "false") { i += 5; return false; }
                throw new FormatException("Invalid literal");
            }
            if (c == 'n')
            {
                if (i + 4 <= s.Length && s.Substring(i, 4) == "null") { i += 4; return null; }
                throw new FormatException("Invalid literal");
            }
            if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(s, ref i);
            throw new FormatException("Unexpected token");
        }

        private static Dictionary<string, object> ParseDict(string s, ref int i)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // skip '{'
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return dict; }
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("Expected string key");
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("Expected ':'");
                i++;
                object val = ParseValue(s, ref i);
                dict[key] = val;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return dict; }
                throw new FormatException("Expected ',' or '}'");
            }
            throw new FormatException("Unterminated object");
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // skip '['
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (i < s.Length)
            {
                list.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return list; }
                throw new FormatException("Expected ',' or ']'");
            }
            throw new FormatException("Unterminated array");
        }

        private static string ParseString(string s, ref int i)
        {
            i++; // skip '"'
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (i >= s.Length) throw new FormatException("Unterminated escape");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw new FormatException("Invalid unicode escape");
                            int code = int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            i += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            sb.Append(e);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new FormatException("Unterminated string");
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            if (s[i] == '-') i++;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            bool isFloat = false;
            if (i < s.Length && s[i] == '.')
            {
                isFloat = true;
                i++;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                isFloat = true;
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            string numStr = s.Substring(start, i - start);
            if (!isFloat)
            {
                long lv;
                if (long.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out lv))
                    return lv;
            }
            double dv;
            if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out dv))
                return dv;
            throw new FormatException("Invalid number");
        }

        public static string Serialize(object value)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            string str = value as string;
            if (str != null)
            {
                WriteString(sb, str);
                return;
            }
            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }
            if (value is int)
            {
                sb.Append(((int)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is long)
            {
                sb.Append(((long)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is uint)
            {
                sb.Append(((uint)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is double)
            {
                double d = (double)value;
                if (double.IsNaN(d) || double.IsInfinity(d)) d = 0.0;
                sb.Append(d.ToString("0.##", CultureInfo.InvariantCulture));
                return;
            }
            if (value is float)
            {
                float f = (float)value;
                if (float.IsNaN(f) || float.IsInfinity(f)) f = 0f;
                sb.Append(f.ToString("0.##", CultureInfo.InvariantCulture));
                return;
            }
            JsonObj jobj = value as JsonObj;
            if (jobj != null)
            {
                sb.Append('{');
                for (int i = 0; i < jobj.Fields.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteString(sb, jobj.Fields[i].Key);
                    sb.Append(':');
                    WriteValue(sb, jobj.Fields[i].Value);
                }
                sb.Append('}');
                return;
            }
            IDictionary dict = value as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry de in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(de.Key, CultureInfo.InvariantCulture) ?? "");
                    sb.Append(':');
                    WriteValue(sb, de.Value);
                }
                sb.Append('}');
                return;
            }
            IList list = value as IList;
            if (list != null)
            {
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteValue(sb, list[i]);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(s))
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 32)
                                sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                            else
                                sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }

    // ----------------------------------------------------------------------
    // Native COM UIAutomationCore.dll (CUIAutomation8 / CUIAutomation) Interop
    // Verified exact TypeLib GUIDs & vtable slots on Windows 11 (10.0.26300)
    // ----------------------------------------------------------------------
    internal static class NativeUiaCom
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct tagRECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct tagPOINT
        {
            public int x;
            public int y;
        }

        [ComImport, Guid("e22ad333-b25f-460c-83d0-0581107395c9")]
        internal class CUIAutomation8Class { }

        [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
        internal class CUIAutomationClass { }

        [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationCondition { }

        [ComImport, Guid("b32a92b5-bc25-4078-9c08-d7ee95c48e03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationCacheRequest
        {
            void AddProperty(int propertyId);
            void AddPattern(int patternId);
            IUIAutomationCacheRequest Clone();
            int TreeScope { get; set; }
            IUIAutomationCondition TreeFilter { get; set; }
            int AutomationElementMode { get; set; }
        }

        [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationElementArray
        {
            int Length { get; }
            IUIAutomationElement GetElement(int index);
        }

        [ComImport, Guid("619be086-1f4e-4ee4-bafa-210128738730"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationExpandCollapsePattern
        {
            void Expand();
            void Collapse();
            int CurrentExpandCollapseState { get; }
            int CachedExpandCollapseState { get; }
        }

        [ComImport, Guid("a8efa66a-0fda-421a-9194-38021f3578ea"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationSelectionItemPattern
        {
            void Select();
            void AddToSelection();
            void RemoveFromSelection();
            int CurrentIsSelected { get; }
            IUIAutomationElement CurrentSelectionContainer { get; }
            int CachedIsSelected { get; }
            IUIAutomationElement CachedSelectionContainer { get; }
        }

        [ComImport, Guid("94cf8058-9b8d-4ab9-8bfd-4cd0a33c8c70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationTogglePattern
        {
            void Toggle();
            int CurrentToggleState { get; }
            int CachedToggleState { get; }
        }

        [ComImport, Guid("828055ad-355b-4435-86d5-3b51c14a9b1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationLegacyIAccessiblePattern
        {
            void Select(int flagsSelect);
            void DoDefaultAction();
            void SetValue([In, MarshalAs(UnmanagedType.LPWStr)] string szValue);
            int CurrentChildId { get; }
            string CurrentName { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentValue { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentDescription { [return: MarshalAs(UnmanagedType.BStr)] get; }
            uint CurrentRole { get; }
            uint CurrentState { get; }
            string CurrentHelp { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentKeyboardShortcut { [return: MarshalAs(UnmanagedType.BStr)] get; }
            IUIAutomationElementArray GetCurrentSelection();
            string CurrentDefaultAction { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CachedChildId { get; }
            string CachedName { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CachedValue { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CachedDescription { [return: MarshalAs(UnmanagedType.BStr)] get; }
            uint CachedRole { get; }
            uint CachedState { get; }
            string CachedHelp { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CachedKeyboardShortcut { [return: MarshalAs(UnmanagedType.BStr)] get; }
            IUIAutomationElementArray GetCachedSelection();
            string CachedDefaultAction { [return: MarshalAs(UnmanagedType.BStr)] get; }
            IntPtr GetIAccessible();
        }

        [ComImport, Guid("4042c624-389c-4afc-a630-9df854a541fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationTreeWalker
        {
            IUIAutomationElement GetParentElement(IUIAutomationElement element);
            IUIAutomationElement GetFirstChildElement(IUIAutomationElement element);
            IUIAutomationElement GetLastChildElement(IUIAutomationElement element);
            IUIAutomationElement GetNextSiblingElement(IUIAutomationElement element);
            IUIAutomationElement GetPreviousSiblingElement(IUIAutomationElement element);
            IUIAutomationElement NormalizeElement(IUIAutomationElement element);
            IUIAutomationElement GetParentElementBuildCache(IUIAutomationElement element, IUIAutomationCacheRequest cacheRequest);
        }

        [ComImport, Guid("a543cc6a-f4ae-494b-8239-c814481187a8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationTextRange
        {
            [PreserveSig] int Clone(out IUIAutomationTextRange clonedRange);
            [PreserveSig] int Compare(IUIAutomationTextRange range, out int areSame);
            [PreserveSig] int CompareEndpoints(int srcEndPoint, IUIAutomationTextRange range, int targetEndPoint, out int compValue);
            [PreserveSig] int ExpandToEnclosingUnit(int textUnit);
            [PreserveSig] int FindAttribute(int attr, [In, MarshalAs(UnmanagedType.Struct)] object val, int backward, out IUIAutomationTextRange found);
            [PreserveSig] int FindText([In, MarshalAs(UnmanagedType.BStr)] string text, int backward, int ignoreCase, out IUIAutomationTextRange found);
            [PreserveSig] int GetAttributeValue(int attr, [MarshalAs(UnmanagedType.Struct)] out object value);
            [PreserveSig] int GetBoundingRectangles(out IntPtr boundingRects);
            [PreserveSig] int GetEnclosingElement(out IUIAutomationElement enclosingElement);
            [PreserveSig] int GetText(int maxLength, [MarshalAs(UnmanagedType.BStr)] out string text);
        }

        [ComImport, Guid("ce4ae76a-e717-4c98-81ea-47371d028eb6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationTextRangeArray
        {
            [PreserveSig] int get_Length(out int length);
            [PreserveSig] int GetElement(int index, out IUIAutomationTextRange element);
        }

        [ComImport, Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationTextPattern
        {
            [PreserveSig] int RangeFromPoint(tagPOINT pt, out IUIAutomationTextRange range);
            [PreserveSig] int RangeFromChild(IUIAutomationElement child, out IUIAutomationTextRange range);
            [PreserveSig] int GetSelection(out IUIAutomationTextRangeArray ranges);
        }

        [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomationElement
        {
            void SetFocus();
            IntPtr GetRuntimeId();
            IUIAutomationElement FindFirst(int scope, IUIAutomationCondition condition);
            IUIAutomationElementArray FindAll(int scope, IUIAutomationCondition condition);
            IUIAutomationElement FindFirstBuildCache(int scope, IUIAutomationCondition condition, IUIAutomationCacheRequest cacheRequest);
            IUIAutomationElementArray FindAllBuildCache(int scope, IUIAutomationCondition condition, IUIAutomationCacheRequest cacheRequest);
            IUIAutomationElement BuildUpdatedCache(IUIAutomationCacheRequest cacheRequest);
            [return: MarshalAs(UnmanagedType.Struct)] object GetCurrentPropertyValue(int propertyId);
            [return: MarshalAs(UnmanagedType.Struct)] object GetCurrentPropertyValueEx(int propertyId, int ignoreDefaultValue);
            [return: MarshalAs(UnmanagedType.Struct)] object GetCachedPropertyValue(int propertyId);
            [return: MarshalAs(UnmanagedType.Struct)] object GetCachedPropertyValueEx(int propertyId, int ignoreDefaultValue);
            IntPtr GetCurrentPatternAs(int patternId, ref Guid riid);
            IntPtr GetCachedPatternAs(int patternId, ref Guid riid);
            [return: MarshalAs(UnmanagedType.IUnknown)] object GetCurrentPattern(int patternId);
            [return: MarshalAs(UnmanagedType.IUnknown)] object GetCachedPattern(int patternId);
            IUIAutomationElement GetCachedParent();
            IUIAutomationElementArray GetCachedChildren();
            int CurrentProcessId { get; }
            int CurrentControlType { get; }
            string CurrentLocalizedControlType { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentName { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentAcceleratorKey { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentAccessKey { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CurrentHasKeyboardFocus { get; }
            int CurrentIsKeyboardFocusable { get; }
            int CurrentIsEnabled { get; }
            string CurrentAutomationId { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentClassName { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentHelpText { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CurrentCulture { get; }
            int CurrentIsControlElement { get; }
            int CurrentIsContentElement { get; }
            int CurrentIsPassword { get; }
            IntPtr CurrentNativeWindowHandle { get; }
            string CurrentItemType { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CurrentIsOffscreen { get; }
            int CurrentOrientation { get; }
            string CurrentFrameworkId { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CurrentIsRequiredForForm { get; }
            string CurrentItemStatus { [return: MarshalAs(UnmanagedType.BStr)] get; }
            tagRECT CurrentBoundingRectangle { get; }
            IUIAutomationElement CurrentLabeledBy { get; }
            string CurrentAriaRole { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CurrentAriaProperties { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CurrentIsDataValidForForm { get; }
            IUIAutomationElementArray CurrentControllerFor { get; }
            IUIAutomationElementArray CurrentDescribedBy { get; }
            IUIAutomationElementArray CurrentFlowsTo { get; }
            string CurrentProviderDescription { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CachedProcessId { get; }
            int CachedControlType { get; }
            string CachedLocalizedControlType { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CachedName { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CachedAcceleratorKey { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CachedAccessKey { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CachedHasKeyboardFocus { get; }
            int CachedIsKeyboardFocusable { get; }
            int CachedIsEnabled { get; }
            string CachedAutomationId { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CachedClassName { [return: MarshalAs(UnmanagedType.BStr)] get; }
            string CachedHelpText { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CachedCulture { get; }
            int CachedIsControlElement { get; }
            int CachedIsContentElement { get; }
            int CachedIsPassword { get; }
            IntPtr CachedNativeWindowHandle { get; }
            string CachedItemType { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CachedIsOffscreen { get; }
            int CachedOrientation { get; }
            string CachedFrameworkId { [return: MarshalAs(UnmanagedType.BStr)] get; }
            int CachedIsRequiredForForm { get; }
            string CachedItemStatus { [return: MarshalAs(UnmanagedType.BStr)] get; }
            tagRECT CachedBoundingRectangle { get; }
        }

        [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IUIAutomation
        {
            int CompareElements(IUIAutomationElement el1, IUIAutomationElement el2);
            int CompareRuntimeIds(IntPtr runtimeId1, IntPtr runtimeId2);
            IUIAutomationElement GetRootElement();
            IUIAutomationElement ElementFromHandle(IntPtr hwnd);
            IUIAutomationElement ElementFromPoint(tagPOINT pt);
            IUIAutomationElement GetFocusedElement();
            IUIAutomationElement GetRootElementBuildCache(IUIAutomationCacheRequest cacheRequest);
            IUIAutomationElement ElementFromHandleBuildCache(IntPtr hwnd, IUIAutomationCacheRequest cacheRequest);
            IUIAutomationElement ElementFromPointBuildCache(tagPOINT pt, IUIAutomationCacheRequest cacheRequest);
            IUIAutomationElement GetFocusedElementBuildCache(IUIAutomationCacheRequest cacheRequest);
            [return: MarshalAs(UnmanagedType.IUnknown)] object CreateTreeWalker(IUIAutomationCondition pCondition);
            object ControlViewWalker { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
            object ContentViewWalker { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
            object RawViewWalker { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
            IUIAutomationCondition RawViewCondition { get; }
            IUIAutomationCondition ControlViewCondition { get; }
            IUIAutomationCondition ContentViewCondition { get; }
            IUIAutomationCacheRequest CreateCacheRequest();
            IUIAutomationCondition CreateTrueCondition();
            IUIAutomationCondition CreateFalseCondition();
            IUIAutomationCondition CreatePropertyCondition(int propertyId, [In, MarshalAs(UnmanagedType.Struct)] object value);
            IUIAutomationCondition CreatePropertyConditionEx(int propertyId, [In, MarshalAs(UnmanagedType.Struct)] object value, int flags);
            IUIAutomationCondition CreateAndCondition(IUIAutomationCondition condition1, IUIAutomationCondition condition2);
            IUIAutomationCondition CreateAndConditionFromArray([In, MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_UNKNOWN)] IUIAutomationCondition[] conditions);
            IntPtr CreateAndConditionFromNativeArray(IntPtr conditions, int conditionCount);
            IUIAutomationCondition CreateOrCondition(IUIAutomationCondition condition1, IUIAutomationCondition condition2);
            IUIAutomationCondition CreateOrConditionFromArray([In, MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_UNKNOWN)] IUIAutomationCondition[] conditions);
        }

        // UIA Property IDs
        internal const int UIA_BoundingRectanglePropertyId = 30001;
        internal const int UIA_ProcessIdPropertyId = 30002;
        internal const int UIA_ControlTypePropertyId = 30003;
        internal const int UIA_LocalizedControlTypePropertyId = 30004;
        internal const int UIA_NamePropertyId = 30005;
        internal const int UIA_AcceleratorKeyPropertyId = 30006;
        internal const int UIA_AccessKeyPropertyId = 30007;
        internal const int UIA_HasKeyboardFocusPropertyId = 30008;
        internal const int UIA_IsKeyboardFocusablePropertyId = 30009;
        internal const int UIA_IsEnabledPropertyId = 30010;
        internal const int UIA_AutomationIdPropertyId = 30011;
        internal const int UIA_ClassNamePropertyId = 30012;
        internal const int UIA_HelpTextPropertyId = 30013;
        internal const int UIA_IsPasswordPropertyId = 30019;
        internal const int UIA_NativeWindowHandlePropertyId = 30020;
        internal const int UIA_IsOffscreenPropertyId = 30022;
        internal const int UIA_IsExpandCollapsePatternAvailablePropertyId = 30028;
        internal const int UIA_IsInvokePatternAvailablePropertyId = 30031;
        internal const int UIA_IsSelectionItemPatternAvailablePropertyId = 30036;
        internal const int UIA_IsTextPatternAvailablePropertyId = 30040;
        internal const int UIA_IsTogglePatternAvailablePropertyId = 30041;
        internal const int UIA_ValueValuePropertyId = 30045;
        internal const int UIA_ExpandCollapseExpandCollapseStatePropertyId = 30070;
        internal const int UIA_SelectionItemIsSelectedPropertyId = 30079;
        internal const int UIA_ToggleToggleStatePropertyId = 30086;
        internal const int UIA_IsLegacyIAccessiblePatternAvailablePropertyId = 30090;
        internal const int UIA_LegacyIAccessibleNamePropertyId = 30092;
        internal const int UIA_LegacyIAccessibleDescriptionPropertyId = 30094;
        internal const int UIA_LegacyIAccessibleStatePropertyId = 30096;
        internal const int UIA_LegacyIAccessibleHelpPropertyId = 30097;
        internal const int UIA_LegacyIAccessibleKeyboardShortcutPropertyId = 30098;
        internal const int UIA_AriaRolePropertyId = 30101;
        internal const int UIA_AriaPropertiesPropertyId = 30102;
        internal const int UIA_FullDescriptionPropertyId = 30159;
        internal const int UIA_IsDialogPropertyId = 30174;

        // UIA Pattern IDs
        internal const int UIA_ExpandCollapsePatternId = 10005;
        internal const int UIA_SelectionItemPatternId = 10010;
        internal const int UIA_TextPatternId = 10014;
        internal const int UIA_TogglePatternId = 10015;
        internal const int UIA_LegacyIAccessiblePatternId = 10018;

        // UIA TreeScope
        internal const int TreeScope_Element = 1;
        internal const int TreeScope_Children = 2;
        internal const int TreeScope_Descendants = 4;
        internal const int TreeScope_Subtree = 7;

        // UIA AutomationElementMode
        internal const int AutomationElementMode_None = 0;
        internal const int AutomationElementMode_Full = 1;

        // UIA ControlType IDs
        internal const int UIA_ButtonControlTypeId = 50000;
        internal const int UIA_CalendarControlTypeId = 50001;
        internal const int UIA_CheckBoxControlTypeId = 50002;
        internal const int UIA_ComboBoxControlTypeId = 50003;
        internal const int UIA_EditControlTypeId = 50004;
        internal const int UIA_HyperlinkControlTypeId = 50005;
        internal const int UIA_ImageControlTypeId = 50006;
        internal const int UIA_ListItemControlTypeId = 50007;
        internal const int UIA_ListControlTypeId = 50008;
        internal const int UIA_MenuControlTypeId = 50009;
        internal const int UIA_MenuBarControlTypeId = 50010;
        internal const int UIA_MenuItemControlTypeId = 50011;
        internal const int UIA_ProgressBarControlTypeId = 50012;
        internal const int UIA_RadioButtonControlTypeId = 50013;
        internal const int UIA_ScrollBarControlTypeId = 50014;
        internal const int UIA_SliderControlTypeId = 50015;
        internal const int UIA_SpinnerControlTypeId = 50016;
        internal const int UIA_StatusBarControlTypeId = 50017;
        internal const int UIA_TabControlTypeId = 50018;
        internal const int UIA_TabItemControlTypeId = 50019;
        internal const int UIA_TextControlTypeId = 50020;
        internal const int UIA_ToolBarControlTypeId = 50021;
        internal const int UIA_ToolTipControlTypeId = 50022;
        internal const int UIA_TreeControlTypeId = 50023;
        internal const int UIA_TreeItemControlTypeId = 50024;
        internal const int UIA_CustomControlTypeId = 50025;
        internal const int UIA_GroupControlTypeId = 50026;
        internal const int UIA_DataItemControlTypeId = 50029;
        internal const int UIA_DocumentControlTypeId = 50030;
        internal const int UIA_SplitButtonControlTypeId = 50031;
        internal const int UIA_WindowControlTypeId = 50032;
        internal const int UIA_PaneControlTypeId = 50033;

        internal static void SafeRelease(object comObj)
        {
            if (comObj != null && Marshal.IsComObject(comObj))
            {
                try { Marshal.FinalReleaseComObject(comObj); } catch { }
            }
        }
    }

    internal static partial class SpacediveUiaProgram
    {
        // Valid 2x2 RGBA PNG for in-memory base64 decode selftest
        private const string SelfTestPngB64 =
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP8zwACTGCSAQANHQEDgslX6wAAAABJRU5ErkJggg==";

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint TOKEN_QUERY = 0x0008;
        private const int TokenIntegrityLevel = 25;
        private const int TokenUIAccess = 26;
        private const uint SECURITY_MANDATORY_HIGH_RID = 0x3000;
        private const uint DESKTOP_READOBJECTS = 0x0001;
        private const int ERROR_ACCESS_DENIED = 5;

        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const int DWMWA_CLOAKED = 14;
        private const int SW_RESTORE = 9;
        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const uint WS_POPUP = 0x80000000u;
        private const uint WS_EX_TOPMOST = 0x00000008u;
        private const uint WS_EX_TOOLWINDOW = 0x00000080u;
        private const uint WS_EX_NOACTIVATE = 0x08000000u;
        private const uint WM_GETTEXT = 0x000Du;
        private const uint SMTO_ABORTIFHUNG = 0x0002u;
        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;
        private const int ES_PASSWORD = 0x0020;
        private const uint GW_OWNER = 4;
        private const uint GA_ROOT = 2;

        private const uint CWP_SKIPINVISIBLE = 0x0001;
        private const uint CWP_SKIPDISABLED = 0x0002;
        private const uint CWP_SKIPTRANSPARENT = 0x0004;

        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const uint WM_CHAR = 0x0102;

        private const uint WM_MOUSEMOVE = 0x0200;
        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;
        private const uint WM_LBUTTONDBLCLK = 0x0203;
        private const uint WM_RBUTTONDOWN = 0x0204;
        private const uint WM_RBUTTONUP = 0x0205;
        private const uint WM_RBUTTONDBLCLK = 0x0206;
        private const uint WM_MBUTTONDOWN = 0x0207;
        private const uint WM_MBUTTONUP = 0x0208;
        private const uint WM_MOUSEWHEEL = 0x020A;
        private const uint WM_MOUSEHWHEEL = 0x020E;

        private const int MK_LBUTTON = 0x0001;
        private const int MK_RBUTTON = 0x0002;
        private const int MK_MBUTTON = 0x0010;
        private const int WHEEL_DELTA = 120;

        private const int VK_TAB = 0x09;
        private const int VK_RETURN = 0x0D;

        // WinEventHook constants
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint EVENT_SYSTEM_MENUPOPUPSTART = 0x0006;
        private const uint EVENT_SYSTEM_MENUPOPUPEND = 0x0007;
        private const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
        private const uint EVENT_SYSTEM_SCROLLINGEND = 0x0013;
        private const uint EVENT_OBJECT_SHOW = 0x8002;
        private const uint EVENT_OBJECT_HIDE = 0x8003;
        private const uint EVENT_OBJECT_FOCUS = 0x8005;
        private const uint EVENT_OBJECT_SELECTION = 0x8006;
        private const uint EVENT_OBJECT_STATECHANGE = 0x800A;
        private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        private const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
        private const uint EVENT_OBJECT_VALUECHANGE = 0x800E;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        private const int OBJID_WINDOW = 0;
        private const int OBJID_CURSOR = -9;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SID_AND_ATTRIBUTES
        {
            public IntPtr Sid;
            public uint Attributes;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        private delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime);

        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsHungAppWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int InternalGetWindowText(IntPtr hWnd, StringBuilder pString, int cchMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLengthW(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll")]
        private static extern IntPtr ChildWindowFromPointEx(IntPtr hwndParent, POINT pt, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll")]
        private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseDesktop(IntPtr hDesktop);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int DwmGetWindowAttributeRect(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeoutStringW(
            IntPtr hWnd,
            uint Msg,
            IntPtr wParam,
            StringBuilder lParam,
            uint fuFlags,
            uint uTimeout,
            out UIntPtr lpdwResult);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(
            IntPtr TokenHandle,
            int TokenInformationClass,
            IntPtr TokenInformation,
            uint TokenInformationLength,
            out uint ReturnLength);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

        private static readonly string SpacediveRootDir = InitSpacediveRoot();
        private static readonly uint SelfPid = InitSelfPid();

        private static readonly object PidCacheLock = new object();
        private static readonly Dictionary<uint, string> PidExePathCache = new Dictionary<uint, string>();
        private static readonly Dictionary<uint, bool> PidHighIlCache = new Dictionary<uint, bool>();
        private static DateTime NextPidCachePurgeUtc = DateTime.UtcNow.AddSeconds(15);

        // ------------------------------------------------------------------
        // SetWinEventHook UI generation tracker & <1ms state / password cache
        // ------------------------------------------------------------------
        private static long UiGeneration = 1;
        private static readonly object WinGenLock = new object();
        private static readonly Dictionary<IntPtr, long> WindowUiGen = new Dictionary<IntPtr, long>();
        private static Thread WinEventThread;
        private static readonly object WinEventInitLock = new object();
        // Pinned static delegate so GC never collects the callback passed to SetWinEventHook
        private static readonly WinEventDelegate PinnedWinEventProc = OnWinEventCallback;

        private sealed class StateCacheSnapshot
        {
            public long UiGen;
            public IntPtr FgHwnd;
            public long TimestampMs;
            public string FrontmostApp;
            public int FrontmostPid;
            public bool HighIl;
            public bool HasFocus;
            public string FocusRole;
            public string FocusTitle;
            public string FocusContext;
            public List<object> SecureRects;
        }

        private static readonly object StateCacheLock = new object();
        private static StateCacheSnapshot CachedState;

        private sealed class WindowPwdCacheEntry
        {
            public long WindowGen;
            public RECT WinRect;
            public long ScannedAtMs;
            public List<int[]> Rects;
        }

        private static readonly Dictionary<IntPtr, WindowPwdCacheEntry> WindowPwdCache =
            new Dictionary<IntPtr, WindowPwdCacheEntry>();

        private sealed class AxQueryCacheSnapshot
        {
            public IntPtr TargetHwnd;
            public long UiGen;
            public RECT WinRect;
            public long TimestampMs;
            public List<object> Windows;
            public List<object> Elements;
            public List<object> SecureRects;
            public int ElapsedMs;
        }

        private static AxQueryCacheSnapshot CachedAxQuery;
        private static readonly HashSet<IntPtr> ProbedChromiumHwnds = new HashSet<IntPtr>();

        // Native COM CUIAutomation8 singletons (owned and accessed exclusively on MTA worker)
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomation TlsNativeUia;
        [ThreadStatic]
        private static bool TlsNativeUiaAttempted;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsSubtreeCacheReq;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsEditValCacheReq;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCondition TlsEditOrComboCond;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsPwdCacheReq;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCondition TlsPwdTrueCond;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsFocusCacheReq;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsToolbarSubtreeCacheReq;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsToolbarFastWebCacheReq;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsPopupRawSubtreeCacheReq;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsLivePatternProbeCacheReq;
        [ThreadStatic]
        private static NativeUiaCom.IUIAutomationCacheRequest TlsTooltipPointCacheReq;

        // ------------------------------------------------------------------
        // Ref-counted MtaWorkItem (0 ManualResetEvent leak + bounded threads)
        // ------------------------------------------------------------------
        private sealed class MtaWorkItem
        {
            public Func<JsonObj> Action;
            public JsonObj Result;
            public Exception Error;
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            private int _refCount = 2; // 1 for caller, 1 for worker

            public void ReleaseDone()
            {
                if (Interlocked.Decrement(ref _refCount) == 0)
                {
                    try { Done.Close(); } catch { }
                }
            }
        }

        private const int MaxLiveMtaWorkers = 3;
        private static readonly object WorkerLock = new object();
        private static readonly Queue<MtaWorkItem> WorkQueue = new Queue<MtaWorkItem>();
        private static readonly AutoResetEvent WorkSignal = new AutoResetEvent(false);
        private static Thread CurrentMtaThread;
        private static int ActiveMtaThreadCount = 0;

        private static readonly Stopwatch MonotonicClock = Stopwatch.StartNew();

        private static long NowMs()
        {
            return MonotonicClock.ElapsedMilliseconds;
        }

        private static uint InitSelfPid()
        {
            using (Process p = Process.GetCurrentProcess())
            {
                return (uint)p.Id;
            }
        }

        private static string InitSpacediveRoot()
        {
            try
            {
                string baseDir = (AppDomain.CurrentDomain.BaseDirectory ?? "").TrimEnd('\\', '/');
                string leaf = Path.GetFileName(baseDir) ?? "";
                if (string.Equals(leaf, "bin", StringComparison.OrdinalIgnoreCase))
                {
                    string root = Path.GetFullPath(Path.Combine(baseDir, ".."));
                    return root.TrimEnd('\\', '/') + "\\";
                }
                return @"D:\hermes\spacedive\";
            }
            catch
            {
                return @"D:\hermes\spacedive\";
            }
        }

        private static void InitDpiAwareness()
        {
            try
            {
                IntPtr res = SetProcessDpiAwarenessContext(new IntPtr(-4));
                if (res != IntPtr.Zero) return;
            }
            catch { }

            try
            {
                if (SetProcessDpiAwareness(2) == 0) return;
            }
            catch { }

            try
            {
                SetProcessDPIAware();
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // Background Win32 Message-Pump Thread for SetWinEventHook
        // ------------------------------------------------------------------
        private static void EnsureWinEventHookStarted()
        {
            lock (WinEventInitLock)
            {
                if (WinEventThread != null && WinEventThread.IsAlive) return;
                var ready = new ManualResetEvent(false);
                var t = new Thread(delegate()
                {
                    WinEventPumpLoop(ready);
                });
                t.Name = "SpacediveWinEventHook";
                t.IsBackground = true;
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                WinEventThread = t;
                try { ready.WaitOne(250); } catch { }
                try { ready.Close(); } catch { }
            }
        }

        private static void WinEventPumpLoop(ManualResetEvent ready)
        {
            IntPtr h1 = IntPtr.Zero;
            IntPtr h2 = IntPtr.Zero;
            uint flags = WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS;
            try
            {
                // System foreground, menu popup start/end, movesize end, scrolling end
                h1 = SetWinEventHook(
                    EVENT_SYSTEM_FOREGROUND,
                    EVENT_SYSTEM_SCROLLINGEND,
                    IntPtr.Zero,
                    PinnedWinEventProc,
                    0,
                    0,
                    flags);

                // Object show, hide, focus, selection, statechange, window locationchange, valuechange
                h2 = SetWinEventHook(
                    EVENT_OBJECT_SHOW,
                    EVENT_OBJECT_VALUECHANGE,
                    IntPtr.Zero,
                    PinnedWinEventProc,
                    0,
                    0,
                    flags);
            }
            catch { }
            finally
            {
                try { ready.Set(); } catch { }
            }

            try
            {
                MSG msg;
                while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }
            }
            catch { }
            finally
            {
                if (h1 != IntPtr.Zero) { try { UnhookWinEvent(h1); } catch { } }
                if (h2 != IntPtr.Zero) { try { UnhookWinEvent(h2); } catch { } }
            }
        }

        private static void OnWinEventCallback(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            // Never bump generation on cursor movement!
            if (idObject == OBJID_CURSOR) return;

            if (eventType == EVENT_OBJECT_LOCATIONCHANGE)
            {
                // Only track top-level / child HWND window moves & resizes, not internal caret ticks
                if (idObject != OBJID_WINDOW || hwnd == IntPtr.Zero) return;
            }
            else if (eventType != EVENT_SYSTEM_FOREGROUND &&
                     eventType != EVENT_SYSTEM_MENUPOPUPSTART &&
                     eventType != EVENT_SYSTEM_MENUPOPUPEND &&
                     eventType != EVENT_SYSTEM_MOVESIZEEND &&
                     eventType != EVENT_SYSTEM_SCROLLINGEND &&
                     eventType != EVENT_OBJECT_SHOW &&
                     eventType != EVENT_OBJECT_HIDE &&
                     eventType != EVENT_OBJECT_FOCUS &&
                     eventType != EVENT_OBJECT_SELECTION &&
                     eventType != EVENT_OBJECT_STATECHANGE &&
                     eventType != EVENT_OBJECT_NAMECHANGE &&
                     eventType != EVENT_OBJECT_VALUECHANGE)
            {
                return;
            }

            if (hwnd != IntPtr.Zero)
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == SelfPid) return;
            }

            long gen = Interlocked.Increment(ref UiGeneration);
            if (hwnd != IntPtr.Zero)
            {
                IntPtr root = IntPtr.Zero;
                try { root = GetAncestor(hwnd, GA_ROOT); } catch { }
                if (root == IntPtr.Zero) root = hwnd;
                lock (WinGenLock)
                {
                    if (WindowUiGen.Count > 512) WindowUiGen.Clear();
                    WindowUiGen[root] = gen;
                }
            }
        }

        private static long GetWindowUiGen(IntPtr rootHwnd)
        {
            if (rootHwnd == IntPtr.Zero) return Interlocked.Read(ref UiGeneration);
            lock (WinGenLock)
            {
                long g;
                return WindowUiGen.TryGetValue(rootHwnd, out g) ? g : 0L;
            }
        }

        // ------------------------------------------------------------------
        // Native COM CUIAutomation8 Initialization on MTA Worker
        // ------------------------------------------------------------------
        private static NativeUiaCom.IUIAutomation GetNativeUia()
        {
            if (TlsNativeUia != null) return TlsNativeUia;
            if (TlsNativeUiaAttempted) return null;
            TlsNativeUiaAttempted = true;

            NativeUiaCom.IUIAutomation uia = null;
            try
            {
                uia = (NativeUiaCom.IUIAutomation)new NativeUiaCom.CUIAutomation8Class();
            }
            catch
            {
                try
                {
                    uia = (NativeUiaCom.IUIAutomation)new NativeUiaCom.CUIAutomationClass();
                }
                catch
                {
                    uia = null;
                }
            }

            if (uia == null) return null;

            try
            {
                NativeUiaCom.IUIAutomationCondition ctrlFilter = uia.ControlViewCondition;

                var subReq = uia.CreateCacheRequest();
                AddCoreSubtreeProperties(subReq);
                subReq.TreeFilter = ctrlFilter;
                subReq.TreeScope = NativeUiaCom.TreeScope_Subtree;
                subReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_None;

                var editValReq = uia.CreateCacheRequest();
                editValReq.AddProperty(NativeUiaCom.UIA_BoundingRectanglePropertyId);
                editValReq.AddProperty(NativeUiaCom.UIA_IsOffscreenPropertyId);
                editValReq.AddProperty(NativeUiaCom.UIA_IsPasswordPropertyId);
                editValReq.AddProperty(NativeUiaCom.UIA_ValueValuePropertyId);
                editValReq.TreeFilter = ctrlFilter;
                editValReq.TreeScope = NativeUiaCom.TreeScope_Element;
                editValReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_None;

                var editCond = uia.CreatePropertyCondition(NativeUiaCom.UIA_ControlTypePropertyId, NativeUiaCom.UIA_EditControlTypeId);
                var comboCond = uia.CreatePropertyCondition(NativeUiaCom.UIA_ControlTypePropertyId, NativeUiaCom.UIA_ComboBoxControlTypeId);
                var editOrCombo = uia.CreateOrCondition(editCond, comboCond);

                var pwdReq = uia.CreateCacheRequest();
                pwdReq.AddProperty(NativeUiaCom.UIA_BoundingRectanglePropertyId);
                pwdReq.AddProperty(NativeUiaCom.UIA_IsOffscreenPropertyId);
                pwdReq.AddProperty(NativeUiaCom.UIA_IsPasswordPropertyId);
                pwdReq.TreeFilter = ctrlFilter;
                pwdReq.TreeScope = NativeUiaCom.TreeScope_Element;
                pwdReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_None;

                var pwdCond = uia.CreatePropertyCondition(NativeUiaCom.UIA_IsPasswordPropertyId, true);

                var focusReq = uia.CreateCacheRequest();
                focusReq.AddProperty(NativeUiaCom.UIA_ProcessIdPropertyId);
                focusReq.AddProperty(NativeUiaCom.UIA_ControlTypePropertyId);
                focusReq.AddProperty(NativeUiaCom.UIA_NamePropertyId);
                focusReq.AddProperty(NativeUiaCom.UIA_HelpTextPropertyId);
                focusReq.AddProperty(NativeUiaCom.UIA_ClassNamePropertyId);
                focusReq.AddProperty(NativeUiaCom.UIA_IsPasswordPropertyId);
                focusReq.AddProperty(NativeUiaCom.UIA_BoundingRectanglePropertyId);
                focusReq.AddProperty(NativeUiaCom.UIA_IsTextPatternAvailablePropertyId);
                focusReq.TreeFilter = ctrlFilter;
                focusReq.TreeScope = NativeUiaCom.TreeScope_Element;
                focusReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_Full;

                TlsSubtreeCacheReq = subReq;
                TlsEditValCacheReq = editValReq;
                TlsEditOrComboCond = editOrCombo;
                TlsPwdCacheReq = pwdReq;
                TlsPwdTrueCond = pwdCond;
                TlsFocusCacheReq = focusReq;

                NativeUiaCom.IUIAutomationCondition rawFilter = uia.RawViewCondition;

                var tbSubReq = uia.CreateCacheRequest();
                AddToolbarSubtreeProperties(tbSubReq);
                tbSubReq.TreeFilter = ctrlFilter;
                tbSubReq.TreeScope = NativeUiaCom.TreeScope_Subtree;
                tbSubReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_None;

                var popRawReq = uia.CreateCacheRequest();
                AddToolbarSubtreeProperties(popRawReq);
                popRawReq.TreeFilter = rawFilter;
                popRawReq.TreeScope = NativeUiaCom.TreeScope_Subtree;
                popRawReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_None;

                var livePatReq = uia.CreateCacheRequest();
                AddToolbarSubtreeProperties(livePatReq);
                livePatReq.AddPattern(NativeUiaCom.UIA_ExpandCollapsePatternId);
                livePatReq.AddPattern(NativeUiaCom.UIA_SelectionItemPatternId);
                livePatReq.AddPattern(NativeUiaCom.UIA_TogglePatternId);
                livePatReq.AddPattern(NativeUiaCom.UIA_LegacyIAccessiblePatternId);
                livePatReq.TreeFilter = rawFilter;
                livePatReq.TreeScope = NativeUiaCom.TreeScope_Element;
                livePatReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_Full;

                var ttPtReq = uia.CreateCacheRequest();
                ttPtReq.AddProperty(NativeUiaCom.UIA_ProcessIdPropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_ControlTypePropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_NamePropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_HelpTextPropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_FullDescriptionPropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_ClassNamePropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_AriaRolePropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_IsPasswordPropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_IsOffscreenPropertyId);
                ttPtReq.AddProperty(NativeUiaCom.UIA_BoundingRectanglePropertyId);
                ttPtReq.TreeFilter = rawFilter;
                ttPtReq.TreeScope = NativeUiaCom.TreeScope_Element;
                ttPtReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_Full;

                var tbFastWebReq = uia.CreateCacheRequest();
                AddToolbarFastNativeProperties(tbFastWebReq);
                tbFastWebReq.TreeFilter = ctrlFilter;
                tbFastWebReq.TreeScope = NativeUiaCom.TreeScope_Subtree;
                tbFastWebReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_None;

                TlsToolbarSubtreeCacheReq = tbSubReq;
                TlsToolbarFastWebCacheReq = tbFastWebReq;
                TlsPopupRawSubtreeCacheReq = popRawReq;
                TlsLivePatternProbeCacheReq = livePatReq;
                TlsTooltipPointCacheReq = ttPtReq;
                TlsNativeUia = uia;
            }
            catch
            {
                TlsNativeUia = null;
            }

            return TlsNativeUia;
        }

        private static void AddToolbarFastNativeProperties(NativeUiaCom.IUIAutomationCacheRequest cr)
        {
            AddCoreSubtreeProperties(cr);
            cr.AddProperty(NativeUiaCom.UIA_LocalizedControlTypePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_AcceleratorKeyPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_AccessKeyPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_NativeWindowHandlePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_IsExpandCollapsePatternAvailablePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_IsInvokePatternAvailablePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_IsSelectionItemPatternAvailablePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_IsTogglePatternAvailablePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_ExpandCollapseExpandCollapseStatePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_SelectionItemIsSelectedPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_ToggleToggleStatePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_AriaRolePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_AriaPropertiesPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_FullDescriptionPropertyId);
        }

        private static void AddToolbarSubtreeProperties(NativeUiaCom.IUIAutomationCacheRequest cr)
        {
            AddToolbarFastNativeProperties(cr);
            cr.AddProperty(NativeUiaCom.UIA_IsLegacyIAccessiblePatternAvailablePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_LegacyIAccessibleNamePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_LegacyIAccessibleDescriptionPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_LegacyIAccessibleStatePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_LegacyIAccessibleHelpPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_LegacyIAccessibleKeyboardShortcutPropertyId);
        }

        private static void AddCoreSubtreeProperties(NativeUiaCom.IUIAutomationCacheRequest cr)
        {
            cr.AddProperty(NativeUiaCom.UIA_ControlTypePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_NamePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_BoundingRectanglePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_IsEnabledPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_IsOffscreenPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_IsPasswordPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_AutomationIdPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_HelpTextPropertyId);
            cr.AddProperty(NativeUiaCom.UIA_ClassNamePropertyId);
            cr.AddProperty(NativeUiaCom.UIA_IsKeyboardFocusablePropertyId);
        }

        // ------------------------------------------------------------------
        // Bounded MTA Worker Management (0 Handle Leaks, Max 3 Threads)
        // ------------------------------------------------------------------
        private static void EnsureMtaWorkerLocked()
        {
            if (CurrentMtaThread != null && CurrentMtaThread.IsAlive) return;
            if (Interlocked.CompareExchange(ref ActiveMtaThreadCount, 0, 0) >= MaxLiveMtaWorkers)
                return;
            var t = new Thread(MtaWorkerLoop);
            t.Name = "SpacediveUiaMtaWorker";
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            CurrentMtaThread = t;
        }

        private static void MtaWorkerLoop()
        {
            Interlocked.Increment(ref ActiveMtaThreadCount);
            Thread me = Thread.CurrentThread;
            try
            {
                // Pre-warm native CUIAutomation8 + per-window IsPassword cache so first query is <30ms
                try
                {
                    NativeUiaCom.IUIAutomation uia = GetNativeUia();
                    IntPtr fg = GetForegroundWindow();
                    if (fg != IntPtr.Zero && !IsHungAppWindow(fg))
                    {
                        if (uia != null)
                        {
                            NativeUiaCom.IUIAutomationElement warmEl = uia.ElementFromHandle(fg);
                            if (warmEl != null)
                            {
                                string wn = warmEl.CurrentName;
                                if (wn == null) wn = "";
                                NativeUiaCom.SafeRelease(warmEl);
                            }
                        }
                        else
                        {
                            AutomationElement warm = AutomationElement.FromHandle(fg);
                            if (warm != null)
                            {
                                string warmName = warm.Current.Name;
                                if (warmName == null) warmName = "";
                            }
                        }
                    }
                    // Do not block newly spawned MtaWorker in cold all-window UIA scan before servicing WorkQueue
                }
                catch { }

                while (true)
                {
                    MtaWorkItem item = null;
                    lock (WorkerLock)
                    {
                        if (CurrentMtaThread != me) return;
                        if (WorkQueue.Count > 0)
                            item = WorkQueue.Dequeue();
                    }
                    if (item == null)
                    {
                        WorkSignal.WaitOne(250);
                        continue;
                    }
                    try
                    {
                        item.Result = item.Action();
                    }
                    catch (Exception ex)
                    {
                        item.Error = ex;
                    }
                    finally
                    {
                        try { item.Done.Set(); } catch { }
                        item.ReleaseDone();
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref ActiveMtaThreadCount);
            }
        }

        private static JsonObj RunOnMtaWorker(string id, Func<JsonObj> fn, int timeoutMs)
        {
            var item = new MtaWorkItem();
            item.Action = fn;
            lock (WorkerLock)
            {
                EnsureMtaWorkerLocked();
                if (CurrentMtaThread == null)
                {
                    // All bounded worker slots are wedged in kernel RPC against a hung app
                    item.ReleaseDone();
                    item.ReleaseDone();
                    return MakeError(id, "uia_timeout");
                }
                WorkQueue.Enqueue(item);
            }
            WorkSignal.Set();

            try
            {
                bool finished = item.Done.WaitOne(timeoutMs);
                if (!finished)
                {
                    lock (WorkerLock)
                    {
                        CurrentMtaThread = null;
                        EnsureMtaWorkerLocked();
                    }
                    return MakeError(id, "uia_timeout");
                }
                if (item.Error != null)
                {
                    return MakeError(id, item.Error.GetType().Name + ": " + item.Error.Message);
                }
                return item.Result ?? MakeError(id, "empty_result");
            }
            finally
            {
                item.ReleaseDone();
            }
        }

        private static int GetOpTimeoutMs(string op)
        {
            if (op == "state") return 1400;
            if (op == "ax_query") return 1600;
            if (op == "inspect_toolbar") return 950;
            if (op == "read_tooltips") return 450;
            if (op == "find_window" || op == "selected_text" || op == "ping") return 750;
            if (op == "os" || op == "office") return 2400;
            return 1900;
        }

        private static JsonObj MakeOk(string id)
        {
            return new JsonObj().Add("id", id ?? "").Add("ok", true);
        }

        private static JsonObj MakeError(string id, string error)
        {
            return new JsonObj().Add("id", id ?? "").Add("ok", false).Add("error", error ?? "error");
        }

        private static string GetString(Dictionary<string, object> d, string key, string fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            string s = v as string;
            if (s != null) return s;
            return Convert.ToString(v, CultureInfo.InvariantCulture) ?? fallback;
        }

        private static bool HasNumber(Dictionary<string, object> d, string key)
        {
            if (d == null) return false;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return false;
            if (v is int || v is long || v is double || v is float) return true;
            double parsed;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed);
        }

        private static double GetDouble(Dictionary<string, object> d, string key, double fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is double) return (double)v;
            if (v is long) return (double)(long)v;
            if (v is int) return (double)(int)v;
            if (v is float) return (double)(float)v;
            double parsed;
            if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            return (int)Math.Round(GetDouble(d, key, fallback));
        }

        private static long GetLong(Dictionary<string, object> d, string key, long fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is long) return (long)v;
            if (v is int) return (long)(int)v;
            if (v is double) return (long)Math.Round((double)v);
            if (v is float) return (long)Math.Round((float)v);
            long parsed;
            if (long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            string s = Convert.ToString(v, CultureInfo.InvariantCulture);
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        private static void PurgePidCachesIfDueLocked()
        {
            if (DateTime.UtcNow >= NextPidCachePurgeUtc)
            {
                PidExePathCache.Clear();
                PidHighIlCache.Clear();
                NextPidCachePurgeUtc = DateTime.UtcNow.AddSeconds(15);
            }
        }

        private static string GetProcessExePath(uint pid)
        {
            if (pid == 0) return "";
            lock (PidCacheLock)
            {
                PurgePidCachesIfDueLocked();
                string cached;
                if (PidExePathCache.TryGetValue(pid, out cached))
                    return cached;
            }

            string path = "";
            IntPtr hProc = IntPtr.Zero;
            try
            {
                hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc != IntPtr.Zero)
                {
                    var sb = new StringBuilder(1024);
                    uint size = (uint)sb.Capacity;
                    if (QueryFullProcessImageNameW(hProc, 0, sb, ref size) && size > 0)
                    {
                        path = sb.ToString(0, (int)size);
                    }
                }
            }
            catch { }
            finally
            {
                if (hProc != IntPtr.Zero) CloseHandle(hProc);
            }

            if (string.IsNullOrEmpty(path))
            {
                try
                {
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        path = p.ProcessName ?? "";
                    }
                }
                catch { }
            }

            lock (PidCacheLock)
            {
                PidExePathCache[pid] = path;
            }
            return path;
        }

        private static bool IsInputDesktopInaccessible()
        {
            IntPtr hDesk = IntPtr.Zero;
            try
            {
                hDesk = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
                if (hDesk == IntPtr.Zero)
                {
                    return true; // UAC Secure Desktop or Winlogon Lock Screen
                }
                return false;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hDesk != IntPtr.Zero)
                {
                    try { CloseDesktop(hDesk); } catch { }
                }
            }
        }

        private static bool IsProcessHighIntegrity(uint pid)
        {
            if (pid == 0 || pid == SelfPid) return false;
            lock (PidCacheLock)
            {
                PurgePidCachesIfDueLocked();
                bool cachedIl;
                if (PidHighIlCache.TryGetValue(pid, out cachedIl))
                    return cachedIl;
            }

            bool highIl = false;
            IntPtr hProc = IntPtr.Zero;
            IntPtr hToken = IntPtr.Zero;
            IntPtr pLabel = IntPtr.Zero;
            IntPtr pUiAccess = IntPtr.Zero;
            try
            {
                hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == ERROR_ACCESS_DENIED)
                        highIl = true;
                }
                else
                {
                    if (!OpenProcessToken(hProc, TOKEN_QUERY, out hToken) || hToken == IntPtr.Zero)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == ERROR_ACCESS_DENIED)
                            highIl = true;
                    }
                    else
                    {
                        uint retLen = 0;
                        GetTokenInformation(hToken, TokenIntegrityLevel, IntPtr.Zero, 0, out retLen);
                        if (retLen > 0 && retLen <= 4096)
                        {
                            pLabel = Marshal.AllocHGlobal((int)retLen);
                            if (GetTokenInformation(hToken, TokenIntegrityLevel, pLabel, retLen, out retLen))
                            {
                                SID_AND_ATTRIBUTES saa = (SID_AND_ATTRIBUTES)Marshal.PtrToStructure(pLabel, typeof(SID_AND_ATTRIBUTES));
                                if (saa.Sid != IntPtr.Zero)
                                {
                                    IntPtr pCount = GetSidSubAuthorityCount(saa.Sid);
                                    if (pCount != IntPtr.Zero)
                                    {
                                        int subCount = Marshal.ReadByte(pCount);
                                        if (subCount > 0)
                                        {
                                            IntPtr pRid = GetSidSubAuthority(saa.Sid, (uint)(subCount - 1));
                                            if (pRid != IntPtr.Zero)
                                            {
                                                uint rid = (uint)Marshal.ReadInt32(pRid);
                                                if (rid >= SECURITY_MANDATORY_HIGH_RID)
                                                    highIl = true;
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        if (!highIl)
                        {
                            pUiAccess = Marshal.AllocHGlobal(4);
                            uint uaLen = 0;
                            if (GetTokenInformation(hToken, TokenUIAccess, pUiAccess, 4, out uaLen) && uaLen >= 4)
                            {
                                int uiAccessVal = Marshal.ReadInt32(pUiAccess);
                                if (uiAccessVal != 0)
                                    highIl = true;
                            }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (pUiAccess != IntPtr.Zero) Marshal.FreeHGlobal(pUiAccess);
                if (pLabel != IntPtr.Zero) Marshal.FreeHGlobal(pLabel);
                if (hToken != IntPtr.Zero) CloseHandle(hToken);
                if (hProc != IntPtr.Zero) CloseHandle(hProc);
            }

            lock (PidCacheLock)
            {
                PidHighIlCache[pid] = highIl;
            }
            return highIl;
        }

        private static bool DetectForegroundHighIntegrity(IntPtr resolvedFg, uint resolvedPid)
        {
            if (IsInputDesktopInaccessible()) return true;
            IntPtr rawFg = GetForegroundWindow();
            if (rawFg != IntPtr.Zero)
            {
                uint rawPid;
                GetWindowThreadProcessId(rawFg, out rawPid);
                if (rawPid != 0 && !IsSpacedivePid(rawPid) && IsProcessHighIntegrity(rawPid))
                    return true;
            }
            if (resolvedPid != 0 && !IsSpacedivePid(resolvedPid) && IsProcessHighIntegrity(resolvedPid))
                return true;
            return false;
        }

        private static string GetProcessBaseName(uint pid)
        {
            string exe = GetProcessExePath(pid);
            if (string.IsNullOrEmpty(exe)) return "";
            try
            {
                return Path.GetFileNameWithoutExtension(exe) ?? "";
            }
            catch
            {
                return exe;
            }
        }

        private static bool IsSpacedivePid(uint pid)
        {
            if (pid == 0) return false;
            if (pid == SelfPid) return true;
            string exe = GetProcessExePath(pid);
            if (string.IsNullOrEmpty(exe)) return false;
            if (exe.StartsWith(SpacediveRootDir, StringComparison.OrdinalIgnoreCase))
                return true;
            string baseName = "";
            try { baseName = Path.GetFileNameWithoutExtension(exe) ?? ""; } catch { }
            if (string.Equals(baseName, "Spacedive", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(baseName, "SpacediveUia", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(baseName, "SpacediveVoiceSync", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static string GetWindowTitle(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "";
            try
            {
                var sbFast = new StringBuilder(512);
                int fastGot = InternalGetWindowText(hwnd, sbFast, sbFast.Capacity);
                if (fastGot > 0)
                    return sbFast.ToString(0, fastGot).Trim();

                if (IsHungAppWindow(hwnd))
                    return "";

                int len = GetWindowTextLengthW(hwnd);
                if (len <= 0) return "";
                var sb = new StringBuilder(len + 2);
                int got = GetWindowTextW(hwnd, sb, sb.Capacity);
                return got > 0 ? sb.ToString(0, got).Trim() : "";
            }
            catch
            {
                return "";
            }
        }

        private static string GetWindowClass(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(256);
                int got = GetClassNameW(hwnd, sb, sb.Capacity);
                return got > 0 ? sb.ToString(0, got) : "";
            }
            catch
            {
                return "";
            }
        }

        private static bool IsWindowCloaked(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                int cloaked = 0;
                if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0)
                    return cloaked != 0;
            }
            catch { }
            return false;
        }

        private static bool IsSpacediveWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            return IsSpacedivePid(pid);
        }

        private static bool IsIgnoredShellWindow(IntPtr hwnd, string title, string cls)
        {
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                return true;
            if (string.Equals(title, "Program Manager", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "Windows Input Experience", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "Microsoft Text Input Application", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "Default IME", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(title, "MSCTFIME UI", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static IntPtr GetRealForegroundWindow()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && IsWindow(fg) && !IsSpacediveWindow(fg))
            {
                string fgTitle = GetWindowTitle(fg);
                string fgCls = GetWindowClass(fg);
                if (!IsIgnoredShellWindow(fg, fgTitle, fgCls))
                    return fg;
            }

            IntPtr fallback = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || IsWindowCloaked(hWnd))
                    return true;
                if (IsSpacediveWindow(hWnd))
                    return true;
                string title = GetWindowTitle(hWnd);
                if (string.IsNullOrEmpty(title))
                    return true;
                string cls = GetWindowClass(hWnd);
                if (IsIgnoredShellWindow(hWnd, title, cls))
                    return true;
                RECT r;
                if (!GetWindowRect(hWnd, out r) || (r.Right - r.Left) < 40 || (r.Bottom - r.Top) < 40)
                    return true;
                fallback = hWnd;
                return false; // stop at top-most Z-order match
            }, IntPtr.Zero);

            return fallback != IntPtr.Zero ? fallback : fg;
        }

        private static string ResolveWindowProcessBaseName(IntPtr hwnd, ref uint pid)
        {
            if (hwnd == IntPtr.Zero) return "";
            if (pid == 0) GetWindowThreadProcessId(hwnd, out pid);
            string proc = GetProcessBaseName(pid);
            if (!string.Equals(proc, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                return proc;

            // Resolve hosted UWP / Store app process inside ApplicationFrameHost
            uint hostedPid = 0;
            string hostedName = "";
            uint hostPid = pid;
            EnumChildWindows(hwnd, delegate(IntPtr child, IntPtr lParam)
            {
                uint cpid;
                GetWindowThreadProcessId(child, out cpid);
                if (cpid != 0 && cpid != hostPid && !IsSpacedivePid(cpid))
                {
                    string cname = GetProcessBaseName(cpid);
                    if (!string.IsNullOrEmpty(cname) &&
                        !string.Equals(cname, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                    {
                        hostedPid = cpid;
                        hostedName = cname;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);

            if (hostedPid != 0 && !string.IsNullOrEmpty(hostedName))
            {
                pid = hostedPid;
                return hostedName;
            }
            return proc;
        }

        private static readonly AutomationProperty OptionalIsDialogProperty = LookupOptionalProperty(30174);

        private static AutomationProperty LookupOptionalProperty(int propId)
        {
            try
            {
                return AutomationProperty.LookupById(propId);
            }
            catch
            {
                return null;
            }
        }

        private static bool IsDialogClassName(string className)
        {
            if (string.IsNullOrEmpty(className)) return false;
            return string.Equals(className, "#32770", StringComparison.Ordinal) ||
                   className.IndexOf("ContentDialog", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   className.IndexOf("ModalDialog", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsDialogElement(AutomationElement el, ControlType ct, string className)
        {
            if (IsDialogClassName(className))
                return true;
            if (el == null) return false;
            if (OptionalIsDialogProperty != null)
            {
                try
                {
                    object val = el.GetCurrentPropertyValue(OptionalIsDialogProperty, true);
                    if (val is bool && (bool)val) return true;
                }
                catch { }
            }
            if (ct == ControlType.Window)
            {
                try
                {
                    object wpObj;
                    if (el.TryGetCurrentPattern(WindowPattern.Pattern, out wpObj) && wpObj != null)
                    {
                        if (((WindowPattern)wpObj).Current.IsModal)
                            return true;
                    }
                }
                catch { }
            }
            return false;
        }

        private static string DetectContainerLayerByTypeId(int ctId, string className)
        {
            if (ctId == NativeUiaCom.UIA_MenuControlTypeId ||
                ctId == NativeUiaCom.UIA_MenuBarControlTypeId ||
                string.Equals(className, "#32768", StringComparison.Ordinal))
            {
                return "menu";
            }
            if (ctId == NativeUiaCom.UIA_ToolTipControlTypeId ||
                (!string.IsNullOrEmpty(className) &&
                 (className.IndexOf("Popup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                  className.IndexOf("Flyout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                  className.IndexOf("DropDown", StringComparison.OrdinalIgnoreCase) >= 0)))
            {
                return "popover";
            }
            if (IsDialogClassName(className))
            {
                return "dialog";
            }
            return "";
        }

        private static string DetectContainerLayer(AutomationElement el, ControlType ct, string className)
        {
            if (ct == ControlType.Menu || ct == ControlType.MenuBar || string.Equals(className, "#32768", StringComparison.Ordinal))
                return "menu";
            if (ct == ControlType.ToolTip ||
                (!string.IsNullOrEmpty(className) &&
                 (className.IndexOf("Popup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                  className.IndexOf("Flyout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                  className.IndexOf("DropDown", StringComparison.OrdinalIgnoreCase) >= 0)))
                return "popover";
            if (IsDialogElement(el, ct, className))
                return "dialog";
            return "";
        }

        private static string ReadDialogContextForElement(AutomationElement el, string fallbackWinTitle)
        {
            if (el == null) return fallbackWinTitle ?? "";
            try
            {
                TreeWalker walker = TreeWalker.ControlViewWalker;
                AutomationElement cur = el;
                for (int hop = 0; hop < 6 && cur != null; hop++)
                {
                    if (Automation.Compare(cur, AutomationElement.RootElement)) break;
                    ControlType ct = null;
                    string cls = "";
                    try { ct = cur.Current.ControlType; } catch { }
                    try { cls = cur.Current.ClassName ?? ""; } catch { }
                    if (IsDialogElement(cur, ct, cls))
                    {
                        string dlgTitle = "";
                        try { dlgTitle = (cur.Current.Name ?? "").Trim(); } catch { }
                        var sb = new StringBuilder();
                        if (!string.IsNullOrEmpty(dlgTitle)) sb.Append(dlgTitle);
                        try
                        {
                            AutomationElementCollection texts = cur.FindAll(
                                TreeScope.Children,
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                            if (texts != null)
                            {
                                for (int i = 0; i < texts.Count && i < 3; i++)
                                {
                                    string t = (texts[i].Current.Name ?? "").Trim();
                                    if (!string.IsNullOrEmpty(t) && !string.Equals(t, dlgTitle, StringComparison.OrdinalIgnoreCase))
                                    {
                                        if (sb.Length > 0) sb.Append(" — ");
                                        sb.Append(t);
                                    }
                                }
                            }
                        }
                        catch { }
                        string combined = sb.ToString().Trim();
                        if (!string.IsNullOrEmpty(combined))
                            return combined.Length > 200 ? combined.Substring(0, 200) : combined;
                    }
                    cur = walker.GetParent(cur);
                }
            }
            catch { }
            return fallbackWinTitle ?? "";
        }

        private static string MapControlRoleId(int ctId, bool isSelectionPattern)
        {
            switch (ctId)
            {
                case NativeUiaCom.UIA_EditControlTypeId: return "field";
                case NativeUiaCom.UIA_DocumentControlTypeId: return "document";
                case NativeUiaCom.UIA_ComboBoxControlTypeId: return "combobox";
                case NativeUiaCom.UIA_ButtonControlTypeId:
                case NativeUiaCom.UIA_SplitButtonControlTypeId: return "button";
                case NativeUiaCom.UIA_CheckBoxControlTypeId: return "checkbox";
                case NativeUiaCom.UIA_RadioButtonControlTypeId: return "radiobutton";
                case NativeUiaCom.UIA_HyperlinkControlTypeId: return "link";
                case NativeUiaCom.UIA_MenuItemControlTypeId: return "menuitem";
                case NativeUiaCom.UIA_TabItemControlTypeId: return "tab";
                case NativeUiaCom.UIA_ListItemControlTypeId:
                case NativeUiaCom.UIA_TreeItemControlTypeId: return "listitem";
                case NativeUiaCom.UIA_DataItemControlTypeId: return "cell";
                case NativeUiaCom.UIA_SliderControlTypeId:
                case NativeUiaCom.UIA_SpinnerControlTypeId: return "slider";
                case NativeUiaCom.UIA_TextControlTypeId: return "text";
                case NativeUiaCom.UIA_WindowControlTypeId: return "window";
                case NativeUiaCom.UIA_GroupControlTypeId:
                case NativeUiaCom.UIA_CustomControlTypeId:
                    return isSelectionPattern ? "listitem" : "button";
                default:
                    return "element";
            }
        }

        private static string MapControlRole(ControlType ct)
        {
            if (ct == null) return "element";
            if (ct == ControlType.Edit) return "field";
            if (ct == ControlType.Document) return "document";
            if (ct == ControlType.ComboBox) return "combobox";
            if (ct == ControlType.Button || ct == ControlType.SplitButton) return "button";
            if (ct == ControlType.CheckBox) return "checkbox";
            if (ct == ControlType.RadioButton) return "radiobutton";
            if (ct == ControlType.Hyperlink) return "link";
            if (ct == ControlType.MenuItem) return "menuitem";
            if (ct == ControlType.TabItem) return "tab";
            if (ct == ControlType.ListItem || ct == ControlType.TreeItem) return "listitem";
            if (ct == ControlType.DataItem) return "cell";
            if (ct == ControlType.Slider || ct == ControlType.Spinner) return "slider";
            if (ct == ControlType.Text) return "text";
            if (ct == ControlType.Window) return "window";
            if (ct == ControlType.Group || ct == ControlType.Custom) return "button";

            string prog = ct.ProgrammaticName ?? "";
            int dot = prog.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < prog.Length)
                prog = prog.Substring(dot + 1);
            return string.IsNullOrEmpty(prog) ? "element" : prog.ToLowerInvariant();
        }

        private static bool IsCoreActionableControlId(int ctId)
        {
            return ctId == NativeUiaCom.UIA_ButtonControlTypeId ||
                   ctId == NativeUiaCom.UIA_SplitButtonControlTypeId ||
                   ctId == NativeUiaCom.UIA_EditControlTypeId ||
                   ctId == NativeUiaCom.UIA_DocumentControlTypeId ||
                   ctId == NativeUiaCom.UIA_ComboBoxControlTypeId ||
                   ctId == NativeUiaCom.UIA_CheckBoxControlTypeId ||
                   ctId == NativeUiaCom.UIA_RadioButtonControlTypeId ||
                   ctId == NativeUiaCom.UIA_HyperlinkControlTypeId ||
                   ctId == NativeUiaCom.UIA_MenuItemControlTypeId ||
                   ctId == NativeUiaCom.UIA_TabItemControlTypeId ||
                   ctId == NativeUiaCom.UIA_ListItemControlTypeId ||
                   ctId == NativeUiaCom.UIA_DataItemControlTypeId ||
                   ctId == NativeUiaCom.UIA_TreeItemControlTypeId ||
                   ctId == NativeUiaCom.UIA_SliderControlTypeId ||
                   ctId == NativeUiaCom.UIA_SpinnerControlTypeId;
        }

        private static bool IsInteractiveGroupOrCustomId(
            int ctId,
            bool hasInvoke,
            bool hasSelect,
            bool hasToggle,
            bool isFocusable,
            string name,
            string helpTxt,
            string autoId,
            int ew,
            int eh)
        {
            if (ctId != NativeUiaCom.UIA_GroupControlTypeId && ctId != NativeUiaCom.UIA_CustomControlTypeId)
                return false;
            if (ew > 1400 || eh > 260)
                return false;
            bool hasLabel = !string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(helpTxt) || !string.IsNullOrEmpty(autoId);
            if (!hasLabel)
                return false;
            return hasInvoke || hasSelect || hasToggle || isFocusable;
        }

        private static bool IsActionableControl(ControlType ct)
        {
            if (ct == null) return false;
            return ct == ControlType.Button ||
                   ct == ControlType.SplitButton ||
                   ct == ControlType.Edit ||
                   ct == ControlType.Document ||
                   ct == ControlType.ComboBox ||
                   ct == ControlType.CheckBox ||
                   ct == ControlType.RadioButton ||
                   ct == ControlType.Hyperlink ||
                   ct == ControlType.MenuItem ||
                   ct == ControlType.TabItem ||
                   ct == ControlType.ListItem ||
                   ct == ControlType.DataItem ||
                   ct == ControlType.TreeItem ||
                   ct == ControlType.Slider ||
                   ct == ControlType.Spinner;
        }

        private static bool IsInteractiveManagedGroupOrCustom(AutomationElement el, ControlType ct, string name, string helpTxt, string autoId, int ew, int eh)
        {
            if (el == null || (ct != ControlType.Group && ct != ControlType.Custom)) return false;
            if (ew > 1400 || eh > 260) return false;
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(helpTxt) && string.IsNullOrEmpty(autoId))
                return false;
            try
            {
                bool hasInvoke = false;
                object v = el.GetCachedPropertyValue(AutomationElement.IsInvokePatternAvailableProperty, true);
                if (v is bool && (bool)v) hasInvoke = true;
                if (hasInvoke) return true;
                object vs = el.GetCachedPropertyValue(AutomationElement.IsSelectionItemPatternAvailableProperty, true);
                if (vs is bool && (bool)vs) return true;
                object vt = el.GetCachedPropertyValue(AutomationElement.IsTogglePatternAvailableProperty, true);
                if (vt is bool && (bool)vt) return true;
                object vf = el.GetCachedPropertyValue(AutomationElement.IsKeyboardFocusableProperty, true);
                if (vf is bool && (bool)vf) return true;
            }
            catch { }
            return false;
        }

        private static bool TryUnpackTagRect(NativeUiaCom.tagRECT r, out int x, out int y, out int w, out int h)
        {
            x = r.left;
            y = r.top;
            w = r.right - r.left;
            h = r.bottom - r.top;
            return w >= 0 && h >= 0;
        }

        private static bool TryUnpackRect(System.Windows.Rect r, out int x, out int y, out int w, out int h)
        {
            x = 0; y = 0; w = 0; h = 0;
            if (r.IsEmpty) return false;
            if (double.IsNaN(r.X) || double.IsInfinity(r.X) ||
                double.IsNaN(r.Y) || double.IsInfinity(r.Y) ||
                double.IsNaN(r.Width) || double.IsInfinity(r.Width) ||
                double.IsNaN(r.Height) || double.IsInfinity(r.Height))
            {
                return false;
            }
            x = (int)Math.Round(r.X);
            y = (int)Math.Round(r.Y);
            w = (int)Math.Round(r.Width);
            h = (int)Math.Round(r.Height);
            return w >= 0 && h >= 0;
        }

        private static bool RectEquals(RECT a, RECT b)
        {
            return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
        }

        private static void AddUniquePwdRect(List<int[]> rects, int x, int y, int w, int h)
        {
            if (w <= 1 || h <= 1) return;
            for (int i = 0; i < rects.Count; i++)
            {
                int[] ex = rects[i];
                if (Math.Abs(ex[0] - x) <= 2 &&
                    Math.Abs(ex[1] - y) <= 2 &&
                    Math.Abs(ex[2] - w) <= 2 &&
                    Math.Abs(ex[3] - h) <= 2)
                {
                    return;
                }
            }
            rects.Add(new int[] { x, y, w, h });
        }

        // ------------------------------------------------------------------
        // All-Window Unbounded IsPassword Scanner (Zero Single-Field Unmasking)
        // ------------------------------------------------------------------
        private static List<object> ScanAllVisiblePasswordRects(IntPtr preScannedHwnd, List<int[]> preScannedRects)
        {
            const int GWL_EXSTYLE_IDX = -20;
            const uint WS_EX_TRANSPARENT_FLAG = 0x00000020u;
            const uint WS_EX_LAYERED_FLAG = 0x00080000u;

            long nowMs = NowMs();
            var visibleWindows = new List<KeyValuePair<IntPtr, RECT>>(16);
            var opaqueOccluders = new List<RECT>(8);

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || IsWindowCloaked(hWnd))
                    return true;
                if (IsSpacediveWindow(hWnd))
                    return true;
                string cls = GetWindowClass(hWnd);
                string title = GetWindowTitle(hWnd);
                if (IsIgnoredShellWindow(hWnd, title, cls))
                    return true;
                RECT r;
                if (!GetWindowRect(hWnd, out r) || (r.Right - r.Left) < 20 || (r.Bottom - r.Top) < 16)
                    return true;

                // Inset by 14px to exclude DWM invisible resize gutters when checking 100% Z-order occlusion
                int visL = r.Left + 14;
                int visT = r.Top + 14;
                int visR = r.Right - 14;
                int visB = r.Bottom - 14;
                if (visR > visL && visB > visT)
                {
                    for (int i = 0; i < opaqueOccluders.Count; i++)
                    {
                        RECT occ = opaqueOccluders[i];
                        if (visL >= occ.Left && visT >= occ.Top && visR <= occ.Right && visB <= occ.Bottom)
                        {
                            // 100% occluded behind a higher Z-order opaque window -> 0 pixels visible on screen
                            return true;
                        }
                    }
                }

                visibleWindows.Add(new KeyValuePair<IntPtr, RECT>(hWnd, r));

                uint exStyle = (uint)GetWindowLongW(hWnd, GWL_EXSTYLE_IDX);
                if ((exStyle & (WS_EX_LAYERED_FLAG | WS_EX_TRANSPARENT_FLAG)) == 0 && visR > visL && visB > visT)
                {
                    var occRect = new RECT();
                    occRect.Left = visL;
                    occRect.Top = visT;
                    occRect.Right = visR;
                    occRect.Bottom = visB;
                    opaqueOccluders.Add(occRect);
                }
                return true;
            }, IntPtr.Zero);

            if (WindowPwdCache.Count > 64)
            {
                WindowPwdCache.Clear();
            }

            if (preScannedHwnd != IntPtr.Zero && preScannedRects != null)
            {
                RECT preRect;
                if (GetWindowRect(preScannedHwnd, out preRect))
                {
                    var preEntry = new WindowPwdCacheEntry();
                    preEntry.WindowGen = GetWindowUiGen(preScannedHwnd);
                    preEntry.WinRect = preRect;
                    preEntry.ScannedAtMs = nowMs;
                    preEntry.Rects = preScannedRects;
                    WindowPwdCache[preScannedHwnd] = preEntry;
                }
            }

            NativeUiaCom.IUIAutomation uia = GetNativeUia();
            var unionRects = new List<int[]>(4);

            for (int wIdx = 0; wIdx < visibleWindows.Count; wIdx++)
            {
                IntPtr hWnd = visibleWindows[wIdx].Key;
                RECT wRect = visibleWindows[wIdx].Value;
                long wGen = GetWindowUiGen(hWnd);

                WindowPwdCacheEntry cached;
                if (WindowPwdCache.TryGetValue(hWnd, out cached) && cached != null)
                {
                    if ((hWnd == preScannedHwnd && preScannedRects != null) ||
                        (cached.WindowGen == wGen && RectEquals(cached.WinRect, wRect) && (nowMs - cached.ScannedAtMs) < 2500))
                    {
                        for (int r = 0; r < cached.Rects.Count; r++)
                        {
                            int[] cr = cached.Rects[r];
                            AddUniquePwdRect(unionRects, cr[0], cr[1], cr[2], cr[3]);
                        }
                        continue;
                    }

                    if (IsHungAppWindow(hWnd))
                    {
                        // Fail-safe privacy: keep previous password boxes if window temporarily stops responding
                        for (int r = 0; r < cached.Rects.Count; r++)
                        {
                            int[] cr = cached.Rects[r];
                            AddUniquePwdRect(unionRects, cr[0], cr[1], cr[2], cr[3]);
                        }
                        continue;
                    }
                }
                else if (IsHungAppWindow(hWnd))
                {
                    continue;
                }

                var winRects = new List<int[]>(2);
                bool scannedOk = false;

                if (uia != null && TlsPwdCacheReq != null && TlsPwdTrueCond != null)
                {
                    NativeUiaCom.IUIAutomationElement winEl = null;
                    NativeUiaCom.IUIAutomationElementArray pwds = null;
                    try
                    {
                        winEl = uia.ElementFromHandle(hWnd);
                        if (winEl != null)
                        {
                            pwds = winEl.FindAllBuildCache(NativeUiaCom.TreeScope_Descendants, TlsPwdTrueCond, TlsPwdCacheReq);
                            scannedOk = true;
                            if (pwds != null)
                            {
                                int cnt = pwds.Length;
                                for (int i = 0; i < cnt; i++)
                                {
                                    NativeUiaCom.IUIAutomationElement pel = null;
                                    try
                                    {
                                        pel = pwds.GetElement(i);
                                        if (pel != null && pel.CachedIsOffscreen == 0)
                                        {
                                            int px, py, pw, ph;
                                            if (TryUnpackTagRect(pel.CachedBoundingRectangle, out px, out py, out pw, out ph) && pw > 1 && ph > 1)
                                            {
                                                AddUniquePwdRect(winRects, px, py, pw, ph);
                                            }
                                        }
                                    }
                                    catch { }
                                    finally
                                    {
                                        NativeUiaCom.SafeRelease(pel);
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        NativeUiaCom.SafeRelease(pwds);
                        NativeUiaCom.SafeRelease(winEl);
                    }
                }

                if (!scannedOk)
                {
                    try
                    {
                        var cr = new CacheRequest();
                        cr.Add(AutomationElement.BoundingRectangleProperty);
                        cr.Add(AutomationElement.IsOffscreenProperty);
                        cr.TreeFilter = Automation.ControlViewCondition;
                        cr.TreeScope = TreeScope.Element;
                        using (cr.Activate())
                        {
                            AutomationElement mWin = AutomationElement.FromHandle(hWnd);
                            if (mWin != null)
                            {
                                AutomationElementCollection mPwds = mWin.FindAll(
                                    TreeScope.Descendants,
                                    new PropertyCondition(AutomationElement.IsPasswordProperty, true));
                                if (mPwds != null)
                                {
                                    for (int i = 0; i < mPwds.Count; i++)
                                    {
                                        AutomationElement pel = mPwds[i];
                                        if (pel != null && !pel.Cached.IsOffscreen)
                                        {
                                            int px, py, pw, ph;
                                            if (TryUnpackRect(pel.Cached.BoundingRectangle, out px, out py, out pw, out ph) && pw > 1 && ph > 1)
                                            {
                                                AddUniquePwdRect(winRects, px, py, pw, ph);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }

                var entry = new WindowPwdCacheEntry();
                entry.WindowGen = wGen;
                entry.WinRect = wRect;
                entry.ScannedAtMs = nowMs;
                entry.Rects = winRects;
                WindowPwdCache[hWnd] = entry;

                for (int r = 0; r < winRects.Count; r++)
                {
                    int[] wr = winRects[r];
                    AddUniquePwdRect(unionRects, wr[0], wr[1], wr[2], wr[3]);
                }
            }

            var outList = new List<object>(unionRects.Count);
            for (int i = 0; i < unionRects.Count; i++)
            {
                int[] ur = unionRects[i];
                outList.Add(new List<object>(4) { ur[0], ur[1], ur[2], ur[3] });
            }
            return outList;
        }

        // ------------------------------------------------------------------
        // 1. op="state" (<1ms SetWinEventHook cached + UIPI high_il + all-window secure_rects)
        // ------------------------------------------------------------------
        private static JsonObj BuildStateReplyFromSnapshot(string id, string afterCmd, StateCacheSnapshot snap, long curGen)
        {
            JsonObj res = MakeOk(id)
                .Add("frontmost_app", snap.FrontmostApp ?? "")
                .Add("frontmost_pid", snap.FrontmostPid)
                .Add("fg_hwnd", (long)snap.FgHwnd)
                .Add("high_il", snap.HighIl)
                .Add("ui_gen", curGen)
                .Add("secure_rects", snap.SecureRects ?? new List<object>(0));

            if (snap.HasFocus)
            {
                res.Add("ax_focus", new JsonObj()
                    .Add("role", snap.FocusRole ?? "element")
                    .Add("title", snap.FocusTitle ?? "")
                    .Add("context", snap.FocusContext ?? "")
                    .Add("after_cmd", afterCmd ?? ""));
            }

            return res;
        }

        private static JsonObj HandleState(string id, Dictionary<string, object> req)
        {
            string afterCmd = GetString(req, "after_cmd", "");
            long curGen = Interlocked.Read(ref UiGeneration);
            long nowMs = NowMs();
            IntPtr fg = GetRealForegroundWindow();

            lock (StateCacheLock)
            {
                if (CachedState != null &&
                    CachedState.UiGen == curGen &&
                    CachedState.FgHwnd == fg &&
                    (nowMs - CachedState.TimestampMs) < 2500)
                {
                    return BuildStateReplyFromSnapshot(id, afterCmd, CachedState, curGen);
                }
            }

            uint pid = 0;
            string winTitle = "";
            string procName = "";

            if (fg != IntPtr.Zero)
            {
                GetWindowThreadProcessId(fg, out pid);
                if (IsSpacedivePid(pid))
                {
                    fg = IntPtr.Zero;
                    pid = 0;
                }
                else
                {
                    winTitle = GetWindowTitle(fg);
                    procName = ResolveWindowProcessBaseName(fg, ref pid);
                }
            }

            bool isHighIl = DetectForegroundHighIntegrity(fg, pid);

            string frontmostApp;
            if (string.Equals(procName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(winTitle))
            {
                frontmostApp = winTitle;
            }
            else if (!string.IsNullOrEmpty(winTitle) && !string.IsNullOrEmpty(procName))
            {
                if (winTitle.IndexOf(procName, StringComparison.OrdinalIgnoreCase) >= 0)
                    frontmostApp = winTitle;
                else
                    frontmostApp = winTitle + " (" + procName + ")";
            }
            else if (!string.IsNullOrEmpty(winTitle))
            {
                frontmostApp = winTitle;
            }
            else
            {
                frontmostApp = procName;
            }

            bool hasFocus = false;
            string focusRole = "";
            string focusTitle = "";
            string focusCtx = "";
            int focusedPwdX = 0, focusedPwdY = 0, focusedPwdW = 0, focusedPwdH = 0;
            bool hasFocusedPwdRect = false;

            if (fg != IntPtr.Zero && !IsHungAppWindow(fg))
            {
                NativeUiaCom.IUIAutomation uia = GetNativeUia();
                bool queriedNative = false;
                if (uia != null && TlsFocusCacheReq != null)
                {
                    NativeUiaCom.IUIAutomationElement focused = null;
                    try
                    {
                        focused = uia.GetFocusedElementBuildCache(TlsFocusCacheReq);
                        queriedNative = true;
                        if (focused != null)
                        {
                            uint fPid = (uint)focused.CachedProcessId;
                            if (!IsSpacedivePid(fPid))
                            {
                                int ctId = focused.CachedControlType;
                                bool isPwd = focused.CachedIsPassword != 0;
                                if (isPwd)
                                {
                                    if (TryUnpackTagRect(focused.CachedBoundingRectangle, out focusedPwdX, out focusedPwdY, out focusedPwdW, out focusedPwdH) &&
                                        focusedPwdW > 1 && focusedPwdH > 1)
                                    {
                                        hasFocusedPwdRect = true;
                                    }
                                }
                                focusRole = MapControlRoleId(ctId, false);
                                focusTitle = isPwd ? "Password" : (focused.CachedName ?? "");
                                focusCtx = winTitle ?? "";
                                hasFocus = true;
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        NativeUiaCom.SafeRelease(focused);
                    }
                }

                if (!queriedNative)
                {
                    try
                    {
                        AutomationElement focused = AutomationElement.FocusedElement;
                        if (focused != null)
                        {
                            uint fPid = (uint)focused.Current.ProcessId;
                            if (!IsSpacedivePid(fPid))
                            {
                                ControlType ct = focused.Current.ControlType;
                                bool isPwd = false;
                                try { isPwd = focused.Current.IsPassword; } catch { }
                                if (isPwd)
                                {
                                    if (TryUnpackRect(focused.Current.BoundingRectangle, out focusedPwdX, out focusedPwdY, out focusedPwdW, out focusedPwdH) &&
                                        focusedPwdW > 1 && focusedPwdH > 1)
                                    {
                                        hasFocusedPwdRect = true;
                                    }
                                }
                                focusRole = MapControlRole(ct);
                                focusTitle = isPwd ? "Password" : (focused.Current.Name ?? "");
                                focusCtx = ReadDialogContextForElement(focused, winTitle ?? "");
                                hasFocus = true;
                            }
                        }
                    }
                    catch { }
                }
            }

            // Always return the complete multi-window IsPassword union (never a single-element overwrite!)
            List<object> secureRects = ScanAllVisiblePasswordRects(IntPtr.Zero, null);
            if (hasFocusedPwdRect)
            {
                bool alreadyPresent = false;
                for (int i = 0; i < secureRects.Count; i++)
                {
                    var r = secureRects[i] as List<object>;
                    if (r != null && r.Count >= 4)
                    {
                        int rx = (int)r[0], ry = (int)r[1], rw = (int)r[2], rh = (int)r[3];
                        if (Math.Abs(rx - focusedPwdX) <= 2 && Math.Abs(ry - focusedPwdY) <= 2)
                        {
                            alreadyPresent = true;
                            break;
                        }
                    }
                }
                if (!alreadyPresent)
                {
                    secureRects.Add(new List<object>(4) { focusedPwdX, focusedPwdY, focusedPwdW, focusedPwdH });
                }
            }

            var snap = new StateCacheSnapshot();
            snap.UiGen = curGen;
            snap.FgHwnd = fg;
            snap.TimestampMs = NowMs();
            snap.FrontmostApp = frontmostApp ?? "";
            snap.FrontmostPid = (int)pid;
            snap.HighIl = isHighIl;
            snap.HasFocus = hasFocus;
            snap.FocusRole = focusRole;
            snap.FocusTitle = focusTitle;
            snap.FocusContext = focusCtx;
            snap.SecureRects = secureRects;

            lock (StateCacheLock)
            {
                CachedState = snap;
            }

            return BuildStateReplyFromSnapshot(id, afterCmd, snap, curGen);
        }

        // ------------------------------------------------------------------
        // 2. op="element_at"
        // ------------------------------------------------------------------
        private static string ReadElementValueSafe(AutomationElement el)
        {
            if (el == null) return "";
            try
            {
                if (el.Current.IsPassword) return "";
            }
            catch { }

            try
            {
                object vpObj;
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out vpObj) && vpObj != null)
                {
                    string v = ((ValuePattern)vpObj).Current.Value ?? "";
                    return v.Length > 400 ? v.Substring(0, 400) : v;
                }
            }
            catch { }

            try
            {
                object rvObj;
                if (el.TryGetCurrentPattern(RangeValuePattern.Pattern, out rvObj) && rvObj != null)
                {
                    return ((RangeValuePattern)rvObj).Current.Value.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch { }

            return "";
        }

        private static string ReadNativeElementValueSafe(NativeUiaCom.IUIAutomationElement el)
        {
            if (el == null) return "";
            try
            {
                if (el.CachedIsPassword != 0) return "";
                object valObj = el.GetCurrentPropertyValue(NativeUiaCom.UIA_ValueValuePropertyId);
                string s = valObj as string;
                if (!string.IsNullOrEmpty(s))
                    return s.Length > 160 ? s.Substring(0, 160) : s;
            }
            catch { }
            return "";
        }

        private static List<object> QueryElementChainAt(double x, double y, int depth)
        {
            var chain = new List<object>();
            if (depth < 0) depth = 0;
            if (depth > 16) depth = 16;

            NativeUiaCom.IUIAutomation uia = GetNativeUia();
            if (uia != null && TlsFocusCacheReq != null)
            {
                try
                {
                    var pt = new NativeUiaCom.tagPOINT();
                    pt.x = (int)Math.Round(x);
                    pt.y = (int)Math.Round(y);
                    NativeUiaCom.IUIAutomationElement cur = uia.ElementFromPointBuildCache(pt, TlsFocusCacheReq);
                    if (cur != null && IsSpacedivePid((uint)cur.CachedProcessId))
                    {
                        NativeUiaCom.SafeRelease(cur);
                        IntPtr under = FindDeepestWindowAtPoint(pt.x, pt.y);
                        cur = under != IntPtr.Zero ? uia.ElementFromHandleBuildCache(under, TlsFocusCacheReq) : null;
                    }

                    var walker = uia.ControlViewWalker as NativeUiaCom.IUIAutomationTreeWalker;
                    int steps = 0;
                    while (cur != null && steps <= depth)
                    {
                        try
                        {
                            int ctId = cur.CachedControlType;
                            if (steps > 0 && ctId == NativeUiaCom.UIA_PaneControlTypeId && cur.CachedProcessId == 0)
                                break;

                            bool isPwd = cur.CachedIsPassword != 0;
                            string role = MapControlRoleId(ctId, false);
                            string title = isPwd ? "Password" : (cur.CachedName ?? "");
                            string desc = isPwd ? "" : (cur.CachedHelpText ?? "");
                            string val = "";
                            if (!isPwd && (ctId == NativeUiaCom.UIA_EditControlTypeId || ctId == NativeUiaCom.UIA_ComboBoxControlTypeId))
                            {
                                try
                                {
                                    object rv = cur.GetCurrentPropertyValue(NativeUiaCom.UIA_ValueValuePropertyId);
                                    val = rv as string ?? "";
                                    if (val.Length > 160) val = val.Substring(0, 160);
                                }
                                catch { }
                            }
                            int rx = 0, ry = 0, rw = 0, rh = 0;
                            TryUnpackTagRect(cur.CachedBoundingRectangle, out rx, out ry, out rw, out rh);

                            chain.Add(new JsonObj()
                                .Add("role", role)
                                .Add("title", title)
                                .Add("description", desc)
                                .Add("value", val)
                                .Add("x", rx)
                                .Add("y", ry)
                                .Add("w", rw)
                                .Add("h", rh));

                            if (steps == depth || walker == null)
                                break;

                            NativeUiaCom.IUIAutomationElement parent = null;
                            try { parent = walker.GetParentElementBuildCache(cur, TlsFocusCacheReq); } catch { }
                            NativeUiaCom.SafeRelease(cur);
                            cur = parent;
                            steps++;
                            continue;
                        }
                        finally
                        {
                            if (steps == depth || walker == null)
                            {
                                NativeUiaCom.SafeRelease(cur);
                                cur = null;
                            }
                        }
                    }
                    NativeUiaCom.SafeRelease(cur);
                }
                catch { }
            }

            if (chain.Count == 0 && uia == null)
            {
                try
                {
                    AutomationElement root = AutomationElement.RootElement;
                    AutomationElement cur = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                if (cur != null && IsSpacedivePid((uint)cur.Current.ProcessId))
                {
                    IntPtr under = FindDeepestWindowAtPoint((int)Math.Round(x), (int)Math.Round(y));
                    cur = under != IntPtr.Zero ? AutomationElement.FromHandle(under) : null;
                }
                TreeWalker walker = TreeWalker.ControlViewWalker;

                int steps = 0;
                while (cur != null && steps <= depth)
                {
                    if (steps > 0 && Automation.Compare(cur, root))
                        break;

                    string role = "element";
                    string title = "";
                    string desc = "";
                    string val = "";
                    bool isPwd = false;
                    int rx = 0, ry = 0, rw = 0, rh = 0;

                    try { isPwd = cur.Current.IsPassword; } catch { }
                    try { role = MapControlRole(cur.Current.ControlType); } catch { }
                    try { title = isPwd ? "Password" : (cur.Current.Name ?? ""); } catch { }
                    try { desc = isPwd ? "" : (cur.Current.HelpText ?? ""); } catch { }
                    val = isPwd ? "" : ReadElementValueSafe(cur);
                    try { TryUnpackRect(cur.Current.BoundingRectangle, out rx, out ry, out rw, out rh); } catch { }

                    var node = new JsonObj()
                        .Add("role", role)
                        .Add("title", title)
                        .Add("description", desc)
                        .Add("value", val)
                        .Add("x", rx)
                        .Add("y", ry)
                        .Add("w", rw)
                        .Add("h", rh);
                    chain.Add(node);

                    if (steps == depth || Automation.Compare(cur, root))
                        break;

                    AutomationElement parent = null;
                    try { parent = walker.GetParent(cur); } catch { }
                    cur = parent;
                    steps++;
                }
                }
                catch { }
            }

            if (chain.Count == 0)
            {
                IntPtr hwnd = FindDeepestWindowAtPoint((int)Math.Round(x), (int)Math.Round(y));
                if (hwnd != IntPtr.Zero)
                {
                    RECT wr;
                    int wx = 0, wy = 0, ww = 0, wh = 0;
                    if (GetWindowRect(hwnd, out wr))
                    {
                        wx = wr.Left;
                        wy = wr.Top;
                        ww = Math.Max(0, wr.Right - wr.Left);
                        wh = Math.Max(0, wr.Bottom - wr.Top);
                    }
                    chain.Add(new JsonObj()
                        .Add("role", GetWindowClass(hwnd).ToLowerInvariant())
                        .Add("title", GetWindowTitle(hwnd))
                        .Add("description", "")
                        .Add("value", "")
                        .Add("x", wx)
                        .Add("y", wy)
                        .Add("w", ww)
                        .Add("h", wh));
                }
            }

            return chain;
        }

        private static JsonObj HandleElementAt(string id, Dictionary<string, object> req)
        {
            double x = GetDouble(req, "x", 0.0);
            double y = GetDouble(req, "y", 0.0);
            int depth = GetInt(req, "depth", 4);
            List<object> chain = QueryElementChainAt(x, y, depth);
            return MakeOk(id).Add("chain", chain);
        }

        // ------------------------------------------------------------------
        // 3. op="ax_query" (Fast Native COM CUIAutomation8 + Per-HWND + Sibling WS_POPUP + All-Window IsPassword)
        // ------------------------------------------------------------------
        private struct BfsEntry
        {
            public AutomationElement Element;
            public int Depth;
            public string Layer;
            public string DialogText;
            public string AncestorName;
        }

        private struct NativeBfsEntry
        {
            public NativeUiaCom.IUIAutomationElement Element;
            public int Depth;
            public string Layer;
            public string DialogText;
            public string AncestorName;
        }

        private static bool IsCompositeContentChildClass(string ccls)
        {
            if (string.IsNullOrEmpty(ccls)) return false;
            return ccls.IndexOf("Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   ccls.IndexOf("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   ccls.IndexOf("DesktopWindowXamlSource", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   ccls.IndexOf("DesktopChildSiteBridge", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static List<IntPtr> CollectSiblingPopupWindows(IntPtr targetHwnd, uint rawTargetPid, uint resolvedTargetPid)
        {
            var popups = new List<IntPtr>(4);
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (hWnd == targetHwnd) return true;
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || IsWindowCloaked(hWnd))
                    return true;
                if (IsSpacediveWindow(hWnd))
                    return true;

                string cls = GetWindowClass(hWnd);
                if (IsIgnoredShellWindow(hWnd, "", cls))
                    return true;

                RECT r;
                if (!GetWindowRect(hWnd, out r) || (r.Right - r.Left) < 16 || (r.Bottom - r.Top) < 16)
                    return true;

                uint wPid;
                GetWindowThreadProcessId(hWnd, out wPid);
                IntPtr owner = GetWindow(hWnd, GW_OWNER);
                uint style = unchecked((uint)GetWindowLongW(hWnd, GWL_STYLE));
                bool isPopupStyle = (style & WS_POPUP) != 0;

                bool isMenuClass = string.Equals(cls, "#32768", StringComparison.Ordinal);
                bool isDialogOrFlyoutClass =
                    string.Equals(cls, "#32770", StringComparison.Ordinal) ||
                    cls.IndexOf("Popup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cls.IndexOf("Flyout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cls.IndexOf("DropDown", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cls.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0;

                bool sameOwnerOrPid =
                    owner == targetHwnd ||
                    (wPid != 0 && (wPid == rawTargetPid || wPid == resolvedTargetPid));

                if (isMenuClass || (sameOwnerOrPid && (isPopupStyle || isDialogOrFlyoutClass || owner == targetHwnd)))
                {
                    popups.Add(hWnd);
                }
                return true;
            }, IntPtr.Zero);
            return popups;
        }

        private static bool WalkNativeCachedSubtree(
            NativeUiaCom.IUIAutomation uia,
            IntPtr rootHwnd,
            string initialLayer,
            string initialDialog,
            int maxActionable,
            List<object> layerElementsList,
            List<object> normalElementsList,
            List<int[]> outPwdRects)
        {
            if (uia == null || TlsSubtreeCacheReq == null || rootHwnd == IntPtr.Zero || IsHungAppWindow(rootHwnd))
                return false;

            NativeUiaCom.IUIAutomationElement cachedRoot = null;
            var toRelease = new List<object>(256);
            var editObjsToHydrate = new List<JsonObj>(4);
            try
            {
                cachedRoot = uia.ElementFromHandleBuildCache(rootHwnd, TlsSubtreeCacheReq);
                if (cachedRoot == null)
                    return false;
                toRelease.Add(cachedRoot);

                string rootCls = GetWindowClass(rootHwnd);
                string rootTitle = GetWindowTitle(rootHwnd);
                string rootLayer = !string.IsNullOrEmpty(initialLayer)
                    ? initialLayer
                    : DetectContainerLayerByTypeId(NativeUiaCom.UIA_WindowControlTypeId, rootCls);
                string rootDialog = !string.IsNullOrEmpty(initialDialog)
                    ? initialDialog
                    : (rootLayer == "dialog" ? rootTitle : "");

                var queue = new Queue<NativeBfsEntry>(256);
                var start = new NativeBfsEntry();
                start.Element = cachedRoot;
                start.Depth = 0;
                start.Layer = rootLayer;
                start.DialogText = rootDialog;
                start.AncestorName = "";
                queue.Enqueue(start);

                const int MaxDepth = 32;
                const int MaxVisited = 6000;
                int visited = 0;

                while (queue.Count > 0 && visited < MaxVisited)
                {
                    NativeBfsEntry cur = queue.Dequeue();
                    if (cur.Depth >= MaxDepth) continue;

                    NativeUiaCom.IUIAutomationElementArray kids = null;
                    try { kids = cur.Element.GetCachedChildren(); }
                    catch { continue; }
                    if (kids == null) continue;
                    toRelease.Add(kids);

                    int count = 0;
                    try { count = kids.Length; } catch { continue; }

                    for (int i = 0; i < count && visited < MaxVisited; i++)
                    {
                        visited++;
                        NativeUiaCom.IUIAutomationElement child = null;
                        try { child = kids.GetElement(i); } catch { continue; }
                        if (child == null) continue;
                        toRelease.Add(child);

                        int ctId = 0;
                        string name = "";
                        string autoId = "";
                        string helpTxt = "";
                        string clsName = "";
                        bool enabled = true;
                        bool offscreen = false;
                        bool isPwd = false;
                        bool isFocusable = false;
                        int ex = 0, ey = 0, ew = 0, eh = 0;
                        bool hasRect = false;

                        try
                        {
                            ctId = child.CachedControlType;
                            name = child.CachedName ?? "";
                            autoId = child.CachedAutomationId ?? "";
                            helpTxt = child.CachedHelpText ?? "";
                            clsName = child.CachedClassName ?? "";
                            enabled = child.CachedIsEnabled != 0;
                            offscreen = child.CachedIsOffscreen != 0;
                            isPwd = child.CachedIsPassword != 0;
                            isFocusable = child.CachedIsKeyboardFocusable != 0;
                            hasRect = TryUnpackTagRect(child.CachedBoundingRectangle, out ex, out ey, out ew, out eh);
                        }
                        catch { continue; }

                        // Privacy rule: collect ALL visible password rects across the entire tree (unbounded by maxActionable!)
                        if (isPwd)
                        {
                            if (!offscreen && hasRect && ew > 1 && eh > 1 && outPwdRects != null)
                            {
                                AddUniquePwdRect(outPwdRects, ex, ey, ew, eh);
                            }
                            continue;
                        }

                        string childLayer = cur.Layer;
                        string childDialog = cur.DialogText;
                        string detectedLayer = DetectContainerLayerByTypeId(ctId, clsName);
                        if (!string.IsNullOrEmpty(detectedLayer))
                        {
                            childLayer = detectedLayer;
                            if (detectedLayer == "dialog" && !string.IsNullOrEmpty(name))
                            {
                                childDialog = name;
                            }
                        }

                        bool isRowLikeGroup = (ctId == NativeUiaCom.UIA_GroupControlTypeId || ctId == NativeUiaCom.UIA_CustomControlTypeId) &&
                                              ew >= 180 && eh >= 18 && eh <= 110;
                        bool actionable = IsCoreActionableControlId(ctId) ||
                            IsInteractiveGroupOrCustomId(ctId, false, isRowLikeGroup, false, isFocusable, name, helpTxt, autoId, ew, eh);

                        if (!offscreen && hasRect && ew > 1 && eh > 1 && actionable &&
                            (layerElementsList.Count + normalElementsList.Count) < maxActionable)
                        {
                            var elObj = new JsonObj()
                                .Add("role", MapControlRoleId(ctId, isRowLikeGroup))
                                .Add("title", name)
                                .Add("x", ex)
                                .Add("y", ey)
                                .Add("w", ew)
                                .Add("h", eh)
                                .Add("enabled", enabled);

                            if (!string.IsNullOrEmpty(autoId)) elObj.Add("id", autoId);
                            if (!string.IsNullOrEmpty(helpTxt)) elObj.Add("help", helpTxt);
                            if (string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(cur.AncestorName))
                                elObj.Add("ancestor", cur.AncestorName);
                            if (!string.IsNullOrEmpty(childLayer)) elObj.Add("layer", childLayer);
                            if (!string.IsNullOrEmpty(childDialog)) elObj.Add("dialog", childDialog);

                            if ((ctId == NativeUiaCom.UIA_EditControlTypeId || ctId == NativeUiaCom.UIA_ComboBoxControlTypeId) &&
                                editObjsToHydrate.Count < 16)
                            {
                                editObjsToHydrate.Add(elObj);
                            }

                            if (!string.IsNullOrEmpty(childLayer))
                                layerElementsList.Add(elObj);
                            else
                                normalElementsList.Add(elObj);
                        }

                        // Do NOT prune !offscreen container wrappers — scrolled web/XAML containers often report
                        // IsOffscreen=true while their children are visible inside the viewport!
                        if (cur.Depth + 1 < MaxDepth)
                        {
                            var next = new NativeBfsEntry();
                            next.Element = child;
                            next.Depth = cur.Depth + 1;
                            next.Layer = childLayer;
                            next.DialogText = childDialog;
                            next.AncestorName = (!string.IsNullOrEmpty(name) && ctId != NativeUiaCom.UIA_WindowControlTypeId)
                                ? name
                                : cur.AncestorName;
                            queue.Enqueue(next);
                        }
                    }
                }

                // Hydrate Value.Value ONLY for the few visible non-password Edit/ComboBox controls in 1 lightweight query
                if (editObjsToHydrate.Count > 0 && TlsEditValCacheReq != null && TlsEditOrComboCond != null)
                {
                    NativeUiaCom.IUIAutomationElement liveRoot = null;
                    NativeUiaCom.IUIAutomationElementArray editArr = null;
                    try
                    {
                        liveRoot = uia.ElementFromHandle(rootHwnd);
                        if (liveRoot != null)
                        {
                            editArr = liveRoot.FindAllBuildCache(NativeUiaCom.TreeScope_Descendants, TlsEditOrComboCond, TlsEditValCacheReq);
                            if (editArr != null)
                            {
                                int eLen = editArr.Length;
                                for (int i = 0; i < eLen; i++)
                                {
                                    NativeUiaCom.IUIAutomationElement eel = null;
                                    try
                                    {
                                        eel = editArr.GetElement(i);
                                        if (eel == null || eel.CachedIsOffscreen != 0 || eel.CachedIsPassword != 0)
                                            continue;
                                        int rx, ry, rw, rh;
                                        if (!TryUnpackTagRect(eel.CachedBoundingRectangle, out rx, out ry, out rw, out rh))
                                            continue;
                                        string valStr = eel.GetCachedPropertyValue(NativeUiaCom.UIA_ValueValuePropertyId) as string;
                                        if (string.IsNullOrEmpty(valStr)) continue;
                                        if (valStr.Length > 160) valStr = valStr.Substring(0, 160);
                                        for (int j = 0; j < editObjsToHydrate.Count; j++)
                                        {
                                            JsonObj cand = editObjsToHydrate[j];
                                            int cx = (int)cand.Fields[2].Value;
                                            int cy = (int)cand.Fields[3].Value;
                                            if (Math.Abs(cx - rx) <= 2 && Math.Abs(cy - ry) <= 2)
                                            {
                                                if (!HasJsonField(cand, "value"))
                                                    cand.Add("value", valStr);
                                                break;
                                            }
                                        }
                                    }
                                    catch { }
                                    finally
                                    {
                                        NativeUiaCom.SafeRelease(eel);
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        NativeUiaCom.SafeRelease(editArr);
                        NativeUiaCom.SafeRelease(liveRoot);
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                for (int i = toRelease.Count - 1; i >= 0; i--)
                {
                    NativeUiaCom.SafeRelease(toRelease[i]);
                }
            }
        }

        private static void WalkManagedFallbackSubtree(
            IntPtr rootHwnd,
            IntPtr renderChildHwnd,
            string initialLayer,
            long timeBudgetMs,
            Stopwatch sw,
            int maxActionable,
            List<object> layerElementsList,
            List<object> normalElementsList,
            List<int[]> outPwdRects)
        {
            if (rootHwnd == IntPtr.Zero || IsHungAppWindow(rootHwnd)) return;
            try
            {
                var cacheReq = new CacheRequest();
                cacheReq.Add(AutomationElement.ControlTypeProperty);
                cacheReq.Add(AutomationElement.NameProperty);
                cacheReq.Add(AutomationElement.BoundingRectangleProperty);
                cacheReq.Add(AutomationElement.IsEnabledProperty);
                cacheReq.Add(AutomationElement.IsOffscreenProperty);
                cacheReq.Add(AutomationElement.IsPasswordProperty);
                cacheReq.Add(AutomationElement.AutomationIdProperty);
                cacheReq.Add(AutomationElement.HelpTextProperty);
                cacheReq.Add(AutomationElement.ClassNameProperty);
                cacheReq.Add(AutomationElement.NativeWindowHandleProperty);
                cacheReq.Add(AutomationElement.IsKeyboardFocusableProperty);
                cacheReq.Add(AutomationElement.IsInvokePatternAvailableProperty);
                cacheReq.Add(AutomationElement.IsSelectionItemPatternAvailableProperty);
                cacheReq.Add(AutomationElement.IsTogglePatternAvailableProperty);
                cacheReq.TreeFilter = Automation.ControlViewCondition;
                cacheReq.TreeScope = TreeScope.Element;

                using (cacheReq.Activate())
                {
                    AutomationElement rootEl = AutomationElement.FromHandle(rootHwnd);
                    if (rootEl == null) return;

                    string rootCls = GetWindowClass(rootHwnd);
                    string rootTitle = GetWindowTitle(rootHwnd);
                    string rootLayer = !string.IsNullOrEmpty(initialLayer)
                        ? initialLayer
                        : DetectContainerLayer(rootEl, ControlType.Window, rootCls);
                    string rootDialog = rootLayer == "dialog" ? rootTitle : "";

                    var queue = new Queue<BfsEntry>(256);
                    bool enqueuedRenderChild = false;
                    if (renderChildHwnd != IntPtr.Zero && renderChildHwnd != rootHwnd)
                    {
                        try
                        {
                            AutomationElement renderEl = AutomationElement.FromHandle(renderChildHwnd);
                            if (renderEl != null)
                            {
                                var renderEntry = new BfsEntry();
                                renderEntry.Element = renderEl;
                                renderEntry.Depth = 1;
                                renderEntry.Layer = rootLayer;
                                renderEntry.DialogText = rootDialog;
                                renderEntry.AncestorName = rootTitle;
                                queue.Enqueue(renderEntry);
                                enqueuedRenderChild = true;
                            }
                        }
                        catch { }
                    }

                    var rootEntry = new BfsEntry();
                    rootEntry.Element = rootEl;
                    rootEntry.Depth = 0;
                    rootEntry.Layer = rootLayer;
                    rootEntry.DialogText = rootDialog;
                    rootEntry.AncestorName = "";
                    queue.Enqueue(rootEntry);

                    const int MaxVisited = 3200;
                    const int MaxDepth = 30;
                    int visited = 0;

                    while (queue.Count > 0 &&
                           (layerElementsList.Count + normalElementsList.Count) < maxActionable &&
                           visited < MaxVisited &&
                           (visited == 0 || sw.ElapsedMilliseconds < timeBudgetMs))
                    {
                        BfsEntry cur = queue.Dequeue();
                        if (cur.Depth >= MaxDepth) continue;

                        AutomationElementCollection kids = null;
                        try { kids = cur.Element.FindAll(TreeScope.Children, Condition.TrueCondition); }
                        catch { continue; }
                        if (kids == null) continue;

                        int count = kids.Count;
                        for (int i = 0; i < count; i++)
                        {
                            if ((layerElementsList.Count + normalElementsList.Count) >= maxActionable || visited >= MaxVisited)
                                break;

                            visited++;
                            AutomationElement child = kids[i];
                            if (child == null) continue;

                            // Skip renderChildHwnd when walking rootEl descendants so DOM is NEVER traversed twice!
                            if (enqueuedRenderChild)
                            {
                                try
                                {
                                    int chNh = child.Cached.NativeWindowHandle;
                                    if (chNh != 0 && new IntPtr(chNh) == renderChildHwnd)
                                        continue;
                                }
                                catch { }
                            }

                            ControlType ct = null;
                            string name = "", autoId = "", helpTxt = "", clsName = "";
                            bool enabled = true, offscreen = false, isPwd = false;
                            int ex = 0, ey = 0, ew = 0, eh = 0;
                            bool hasRect = false;

                            try
                            {
                                ct = child.Cached.ControlType;
                                name = child.Cached.Name ?? "";
                                autoId = child.Cached.AutomationId ?? "";
                                helpTxt = child.Cached.HelpText ?? "";
                                clsName = child.Cached.ClassName ?? "";
                                enabled = child.Cached.IsEnabled;
                                offscreen = child.Cached.IsOffscreen;
                                isPwd = child.Cached.IsPassword;
                                hasRect = TryUnpackRect(child.Cached.BoundingRectangle, out ex, out ey, out ew, out eh);
                            }
                            catch { continue; }

                            if (isPwd)
                            {
                                if (!offscreen && hasRect && ew > 1 && eh > 1 && outPwdRects != null)
                                    AddUniquePwdRect(outPwdRects, ex, ey, ew, eh);
                                continue;
                            }

                            string childLayer = cur.Layer;
                            string childDialog = cur.DialogText;
                            string detectedLayer = DetectContainerLayer(child, ct, clsName);
                            if (!string.IsNullOrEmpty(detectedLayer))
                            {
                                childLayer = detectedLayer;
                                if (detectedLayer == "dialog" && !string.IsNullOrEmpty(name))
                                    childDialog = name;
                            }

                            bool actionable = IsActionableControl(ct) ||
                                IsInteractiveManagedGroupOrCustom(child, ct, name, helpTxt, autoId, ew, eh);

                            if (!offscreen && hasRect && ew > 1 && eh > 1 && actionable)
                            {
                                var elObj = new JsonObj()
                                    .Add("role", MapControlRole(ct))
                                    .Add("title", name)
                                    .Add("x", ex)
                                    .Add("y", ey)
                                    .Add("w", ew)
                                    .Add("h", eh)
                                    .Add("enabled", enabled);

                                if (!string.IsNullOrEmpty(autoId)) elObj.Add("id", autoId);
                                if (!string.IsNullOrEmpty(helpTxt)) elObj.Add("help", helpTxt);
                                if (string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(cur.AncestorName))
                                    elObj.Add("ancestor", cur.AncestorName);
                                if (!string.IsNullOrEmpty(childLayer)) elObj.Add("layer", childLayer);
                                if (!string.IsNullOrEmpty(childDialog)) elObj.Add("dialog", childDialog);

                                if (ct == ControlType.Edit || ct == ControlType.ComboBox)
                                {
                                    string plainVal = ReadElementValueSafe(child);
                                    if (!string.IsNullOrEmpty(plainVal))
                                        elObj.Add("value", plainVal.Length > 160 ? plainVal.Substring(0, 160) : plainVal);
                                }

                                if (!string.IsNullOrEmpty(childLayer))
                                    layerElementsList.Add(elObj);
                                else
                                    normalElementsList.Add(elObj);
                            }

                            // Never gate container expansion on !offscreen!
                            if (cur.Depth + 1 < MaxDepth)
                            {
                                var next = new BfsEntry();
                                next.Element = child;
                                next.Depth = cur.Depth + 1;
                                next.Layer = childLayer;
                                next.DialogText = childDialog;
                                next.AncestorName = (!string.IsNullOrEmpty(name) && ct != ControlType.Window)
                                    ? name
                                    : cur.AncestorName;
                                queue.Enqueue(next);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static JsonObj HandleAxQuery(string id, Dictionary<string, object> req)
        {
            Stopwatch sw = Stopwatch.StartNew();
            var windowsList = new List<object>();
            var layerElementsList = new List<object>();
            var normalElementsList = new List<object>();

            long requestedHwndVal = GetLong(req, "hwnd", 0L);
            IntPtr targetHwnd = requestedHwndVal != 0 ? new IntPtr(requestedHwndVal) : GetRealForegroundWindow();

            if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd) || IsSpacediveWindow(targetHwnd))
            {
                List<object> emptyPwds = ScanAllVisiblePasswordRects(IntPtr.Zero, null);
                return MakeOk(id)
                    .Add("windows", windowsList)
                    .Add("elements", normalElementsList)
                    .Add("secure_rects", emptyPwds)
                    .Add("elapsed_ms", (int)sw.ElapsedMilliseconds);
            }

            RECT wr;
            bool hasTargetRect = GetWindowRect(targetHwnd, out wr);
            long curUiGen = Interlocked.Read(ref UiGeneration);
            long nowMs = NowMs();

            // Ultra-fast SetWinEventHook snapshot reuse when UI generation & window rect haven't changed (<350ms)
            AxQueryCacheSnapshot prevSnap = CachedAxQuery;
            if (prevSnap != null &&
                prevSnap.TargetHwnd == targetHwnd &&
                prevSnap.UiGen == curUiGen &&
                hasTargetRect &&
                RectEquals(prevSnap.WinRect, wr) &&
                (nowMs - prevSnap.TimestampMs) < 350)
            {
                return MakeOk(id)
                    .Add("windows", prevSnap.Windows)
                    .Add("elements", prevSnap.Elements)
                    .Add("secure_rects", prevSnap.SecureRects)
                    .Add("elapsed_ms", (int)sw.ElapsedMilliseconds);
            }

            uint rawPid = 0;
            GetWindowThreadProcessId(targetHwnd, out rawPid);
            uint resolvedPid = rawPid;
            ResolveWindowProcessBaseName(targetHwnd, ref resolvedPid);

            // Collect visible sibling WS_POPUP (#32768 context menus, flyouts, dropdowns) owned by target PID
            List<IntPtr> siblingPopups = CollectSiblingPopupWindows(targetHwnd, rawPid, resolvedPid);
            for (int p = 0; p < siblingPopups.Count; p++)
            {
                RECT pr;
                if (GetWindowRect(siblingPopups[p], out pr))
                {
                    int pw = Math.Max(0, pr.Right - pr.Left);
                    int ph = Math.Max(0, pr.Bottom - pr.Top);
                    if (pw > 0 && ph > 0)
                        windowsList.Add(new List<object>(4) { pr.Left, pr.Top, pw, ph });
                }
            }

            if (hasTargetRect)
            {
                int winW = Math.Max(0, wr.Right - wr.Left);
                int winH = Math.Max(0, wr.Bottom - wr.Top);
                windowsList.Add(new List<object>(4) { wr.Left, wr.Top, winW, winH });
            }

            const int MaxActionable = 180;

            // Detect Chromium / Electron / WebView2 / XAML content child; probe lazy Blink AXTree once per Chromium HWND
            IntPtr renderChildHwnd = IntPtr.Zero;
            bool isChromiumRenderChild = false;
            try
            {
                EnumChildWindows(targetHwnd, delegate(IntPtr ch, IntPtr lp)
                {
                    if (!IsWindowVisible(ch)) return true;
                    string ccls = GetWindowClass(ch);
                    if (IsCompositeContentChildClass(ccls))
                    {
                        renderChildHwnd = ch;
                        isChromiumRenderChild = ccls.IndexOf("Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase) >= 0;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);

                if (isChromiumRenderChild && renderChildHwnd != IntPtr.Zero && requestedHwndVal == 0 && !ProbedChromiumHwnds.Contains(renderChildHwnd))
                {
                    if (ProbedChromiumHwnds.Count > 128) ProbedChromiumHwnds.Clear();
                    ProbedChromiumHwnds.Add(renderChildHwnd);
                    RECT rrc;
                    if (GetWindowRect(renderChildHwnd, out rrc) && (rrc.Right - rrc.Left) > 40 && (rrc.Bottom - rrc.Top) > 40)
                    {
                        int probeX = rrc.Left + (rrc.Right - rrc.Left) / 2;
                        int probeY = rrc.Top + (int)((rrc.Bottom - rrc.Top) * 0.32);
                        NativeUiaCom.IUIAutomation uiaProbe = GetNativeUia();
                        if (uiaProbe != null)
                        {
                            var pt = new NativeUiaCom.tagPOINT();
                            pt.x = probeX;
                            pt.y = probeY;
                            NativeUiaCom.IUIAutomationElement pe = null;
                            try { pe = uiaProbe.ElementFromPoint(pt); } catch { }
                            finally { NativeUiaCom.SafeRelease(pe); }
                        }
                        else
                        {
                            try { AutomationElement.FromPoint(new System.Windows.Point(probeX, probeY)); } catch { }
                        }
                    }
                }
            }
            catch { }

            NativeUiaCom.IUIAutomation uia = GetNativeUia();
            var targetPwdRects = new List<int[]>(4);

            // 1. Walk sibling WS_POPUP / #32768 windows FIRST so open menus & flyouts take priority
            for (int p = 0; p < siblingPopups.Count; p++)
            {
                IntPtr popHwnd = siblingPopups[p];
                string popCls = GetWindowClass(popHwnd);
                string popLayer = string.Equals(popCls, "#32768", StringComparison.Ordinal) ? "menu" :
                                  (string.Equals(popCls, "#32770", StringComparison.Ordinal) ? "dialog" : "popover");
                var popPwds = new List<int[]>(2);
                bool popOk = WalkNativeCachedSubtree(
                    uia,
                    popHwnd,
                    popLayer,
                    "",
                    MaxActionable,
                    layerElementsList,
                    normalElementsList,
                    popPwds);
                if (!popOk)
                {
                    WalkManagedFallbackSubtree(
                        popHwnd,
                        IntPtr.Zero,
                        popLayer,
                        180,
                        sw,
                        MaxActionable,
                        layerElementsList,
                        normalElementsList,
                        popPwds);
                }
            }

            // 2. Walk main targetHwnd via single-RPC Native COM CUIAutomation8 BuildCache (with managed fallback)
            bool mainOk = WalkNativeCachedSubtree(
                uia,
                targetHwnd,
                "",
                "",
                MaxActionable,
                layerElementsList,
                normalElementsList,
                targetPwdRects);

            if (!mainOk)
            {
                long budgetMs = renderChildHwnd != IntPtr.Zero ? 320 : 160;
                WalkManagedFallbackSubtree(
                    targetHwnd,
                    renderChildHwnd,
                    "",
                    budgetMs,
                    sw,
                    MaxActionable,
                    layerElementsList,
                    normalElementsList,
                    targetPwdRects);
            }

            // 3. Scan ALL visible non-cloaked top-level windows for IsPassword (unbounded by MaxActionable!)
            List<object> secureRectsList = ScanAllVisiblePasswordRects(targetHwnd, targetPwdRects);

            // Open menus, popovers, and dialogs are listed first!
            var elementsList = new List<object>(layerElementsList.Count + normalElementsList.Count);
            for (int i = 0; i < layerElementsList.Count; i++) elementsList.Add(layerElementsList[i]);
            for (int i = 0; i < normalElementsList.Count; i++) elementsList.Add(normalElementsList[i]);

            int elapsed = (int)sw.ElapsedMilliseconds;
            if (hasTargetRect)
            {
                var snap = new AxQueryCacheSnapshot();
                snap.TargetHwnd = targetHwnd;
                snap.UiGen = curUiGen;
                snap.WinRect = wr;
                snap.TimestampMs = NowMs();
                snap.Windows = windowsList;
                snap.Elements = elementsList;
                snap.SecureRects = secureRectsList;
                snap.ElapsedMs = elapsed;
                CachedAxQuery = snap;
            }

            return MakeOk(id)
                .Add("windows", windowsList)
                .Add("elements", elementsList)
                .Add("secure_rects", secureRectsList)
                .Add("elapsed_ms", elapsed);
        }

        // ------------------------------------------------------------------
        // 3b. op="inspect_toolbar" & op="read_tooltips" (v0.6.0 Native COM CUIAutomation8)
        // ------------------------------------------------------------------
        private sealed class DetectedPopupInfo
        {
            public IntPtr Hwnd;
            public string ClassName;
            public int X;
            public int Y;
            public int W;
            public int H;
            public string Title;
            public bool IsTopLevelHwnd;
        }

        private sealed class ToolbarItemCandidate
        {
            public string Name;
            public string HelpText;
            public string AutomationId;
            public string Accelerator;
            public string Role;
            public string Label;
            public bool IsSelected;
            public bool IsExpanded;
            public bool Enabled;
            public bool InPopup;
            public bool InExplicitToolbar;
            public bool IsCaptionChrome;
            public int X;
            public int Y;
            public int W;
            public int H;
            public int PriorityTier;
        }

        private struct ToolbarBfsNode
        {
            public NativeUiaCom.IUIAutomationElement Element;
            public int Depth;
            public bool InPopup;
            public bool InExplicitToolbar;
            public bool InsidePopupRoot;
        }

        private static string GetCachedStringProp(NativeUiaCom.IUIAutomationElement el, int propId)
        {
            if (el == null) return "";
            object val = null;
            try
            {
                val = el.GetCachedPropertyValueEx(propId, 1);
                string s = val as string;
                return s ?? "";
            }
            catch
            {
                return "";
            }
            finally
            {
                if (val != null && Marshal.IsComObject(val))
                    NativeUiaCom.SafeRelease(val);
            }
        }

        private static int GetCachedIntProp(NativeUiaCom.IUIAutomationElement el, int propId, int fallback)
        {
            if (el == null) return fallback;
            object val = null;
            try
            {
                val = el.GetCachedPropertyValueEx(propId, 1);
                if (val == null || Marshal.IsComObject(val)) return fallback;
                if (val is int) return (int)val;
                if (val is uint) return unchecked((int)(uint)val);
                if (val is bool) return ((bool)val) ? 1 : 0;
                if (val is short) return (short)val;
                return fallback;
            }
            catch
            {
                return fallback;
            }
            finally
            {
                if (val != null && Marshal.IsComObject(val))
                    NativeUiaCom.SafeRelease(val);
            }
        }

        private static bool GetCachedBoolProp(NativeUiaCom.IUIAutomationElement el, int propId)
        {
            return GetCachedIntProp(el, propId, 0) != 0;
        }

        private static bool GetVisiblePhysicalWindowRect(IntPtr hwnd, out RECT r)
        {
            r = new RECT();
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                RECT dr;
                if (DwmGetWindowAttributeRect(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out dr, Marshal.SizeOf(typeof(RECT))) == 0)
                {
                    if ((dr.Right - dr.Left) >= 16 && (dr.Bottom - dr.Top) >= 14)
                    {
                        r = dr;
                        return true;
                    }
                }
            }
            catch { }
            return GetWindowRect(hwnd, out r) && (r.Right - r.Left) > 0 && (r.Bottom - r.Top) > 0;
        }

        private static void GetVirtualScreenBounds(out int vx, out int vy, out int vw, out int vh)
        {
            vx = 0;
            vy = 0;
            vw = 2880;
            vh = 1800;
            try
            {
                int cw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
                int ch = GetSystemMetrics(SM_CYVIRTUALSCREEN);
                if (cw >= 320 && ch >= 240)
                {
                    vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
                    vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
                    vw = cw;
                    vh = ch;
                }
            }
            catch { }
        }

        private static string ReadWindowTextHungSafe(IntPtr hwnd, uint timeoutMs)
        {
            if (hwnd == IntPtr.Zero) return "";
            try
            {
                var sbFast = new StringBuilder(512);
                int fastGot = InternalGetWindowText(hwnd, sbFast, sbFast.Capacity);
                if (fastGot > 0)
                {
                    string fastTxt = CleanHumanText(sbFast.ToString(0, fastGot));
                    if (!string.IsNullOrEmpty(fastTxt))
                        return fastTxt;
                }

                if (IsHungAppWindow(hwnd))
                    return "";

                var sb = new StringBuilder(512);
                UIntPtr res;
                IntPtr ok = SendMessageTimeoutStringW(
                    hwnd,
                    WM_GETTEXT,
                    new IntPtr(sb.Capacity),
                    sb,
                    SMTO_ABORTIFHUNG,
                    timeoutMs,
                    out res);
                if (ok != IntPtr.Zero && sb.Length > 0)
                {
                    return CleanHumanText(sb.ToString());
                }
            }
            catch { }
            return "";
        }

        internal static string CleanHumanText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            bool prevSpace = true;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                // Strip Private Use Area icon font glyphs (Segoe MDL2 / Segoe Fluent Icons U+E000..U+F8FF) and zero-width chars
                if ((c >= '\uE000' && c <= '\uF8FF') || c == '\u200B' || c == '\u200C' || c == '\u200D' || c == '\uFEFF')
                    continue;
                if (c < 32 || char.IsWhiteSpace(c))
                {
                    if (!prevSpace)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                    continue;
                }
                sb.Append(c);
                prevSpace = false;
            }
            while (sb.Length > 0 && sb[sb.Length - 1] == ' ')
                sb.Length--;
            return sb.ToString();
        }

        private static string ExtractPrimaryTooltipLine(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            int start = 0;
            for (int i = 0; i <= raw.Length; i++)
            {
                if (i == raw.Length || raw[i] == '\r' || raw[i] == '\n')
                {
                    if (i > start)
                    {
                        string line = CleanHumanText(raw.Substring(start, i - start));
                        if (!string.IsNullOrEmpty(line))
                        {
                            return line.Length > 96 ? line.Substring(0, 96).Trim() : line;
                        }
                    }
                    start = i + 1;
                }
            }
            string fb = CleanHumanText(raw);
            return fb.Length > 96 ? fb.Substring(0, 96).Trim() : fb;
        }

        private static bool IsTrailingControlSuffixWord(string w)
        {
            if (string.IsNullOrEmpty(w)) return false;
            return string.Equals(w, "Button", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Btn", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Tool", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Item", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Split", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Toggle", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Control", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Icon", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Radio", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "AppBar", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Command", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "Element", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsKnownUppercaseAcronym(string w)
        {
            if (string.IsNullOrEmpty(w)) return false;
            return string.Equals(w, "AI", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "UI", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "2D", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "3D", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "PDF", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "PNG", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "JPG", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "JPEG", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "SVG", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "RGB", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "HEX", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "URL", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(w, "OCR", StringComparison.OrdinalIgnoreCase);
        }

        internal static string HumanizeAutomationId(string rawId)
        {
            if (string.IsNullOrEmpty(rawId)) return "";
            string s = rawId.Trim();
            if (s.Length == 0 || s.Length > 120) return "";
            if (s[0] == '{' && s[s.Length - 1] == '}') return "";

            // Strip namespace/path qualifier if present (e.g. "Microsoft.Paint.PencilButton" -> "PencilButton")
            int lastSep = Math.Max(s.LastIndexOf('.'), Math.Max(s.LastIndexOf('/'), s.LastIndexOf(':')));
            if (lastSep >= 0 && lastSep + 1 < s.Length)
            {
                string tail = s.Substring(lastSep + 1).Trim();
                if (tail.Length >= 2) s = tail;
            }

            // Reject pure numeric IDs or hex/GUID noise
            bool hasAlpha = false;
            int hexOrHyphen = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) hasAlpha = true;
                if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F') || c == '-')
                    hexOrHyphen++;
            }
            if (!hasAlpha) return "";
            if (s.Length >= 24 && hexOrHyphen == s.Length) return "";

            // Strip common technical prefixes
            string[] sepPrefixes = new string[] { "PART_", "m_btn_", "m_btn", "m_", "btn_", "ico_", "cmd_", "chk_", "rdo_", "mnu_", "tab_", "tool_", "item_", "id_" };
            for (int p = 0; p < sepPrefixes.Length; p++)
            {
                string pref = sepPrefixes[p];
                if (s.Length > pref.Length && s.StartsWith(pref, StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(pref.Length);
                    break;
                }
            }
            string[] camelPrefixes = new string[] { "btn", "cmd", "chk", "rdo", "mnu", "ico" };
            for (int p = 0; p < camelPrefixes.Length; p++)
            {
                string pref = camelPrefixes[p];
                if (s.Length > pref.Length + 1 &&
                    s.StartsWith(pref, StringComparison.Ordinal) &&
                    char.IsUpper(s[pref.Length]))
                {
                    s = s.Substring(pref.Length);
                    break;
                }
            }

            // Tokenize on '_', '-', whitespace, CamelCase, and letter<->digit boundaries
            var words = new List<string>(8);
            var cur = new StringBuilder(24);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_' || c == '-' || char.IsWhiteSpace(c))
                {
                    if (cur.Length > 0)
                    {
                        words.Add(cur.ToString());
                        cur.Length = 0;
                    }
                    continue;
                }

                if (cur.Length > 0)
                {
                    char prev = cur[cur.Length - 1];
                    bool prevLower = char.IsLower(prev);
                    bool prevUpper = char.IsUpper(prev);
                    bool prevDigit = char.IsDigit(prev);
                    bool curUpper = char.IsUpper(c);
                    bool curDigit = char.IsDigit(c);
                    bool nextLower = (i + 1 < s.Length) && char.IsLower(s[i + 1]);

                    bool splitHere =
                        (prevLower && curUpper) ||
                        (prevDigit && !curDigit && !(cur.Length == 1 && (c == 'D' || c == 'd'))) ||
                        (!prevDigit && curDigit) ||
                        (prevUpper && curUpper && nextLower && cur.Length > 1);

                    if (splitHere)
                    {
                        words.Add(cur.ToString());
                        cur.Length = 0;
                    }
                }
                cur.Append(c);
            }
            if (cur.Length > 0)
                words.Add(cur.ToString());

            // Strip trailing UI control class suffixes (e.g. "FillWithColorButton" -> "Fill with color", "BrushesSplitButton" -> "Brushes")
            while (words.Count > 1 && IsTrailingControlSuffixWord(words[words.Count - 1]))
            {
                words.RemoveAt(words.Count - 1);
            }
            while (words.Count > 1 &&
                   (string.Equals(words[0], "Button", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(words[0], "Tool", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(words[0], "Item", StringComparison.OrdinalIgnoreCase)))
            {
                words.RemoveAt(0);
            }

            if (words.Count == 0) return "";
            if (words.Count == 1)
            {
                bool onlyDigits = true;
                for (int i = 0; i < words[0].Length; i++)
                {
                    if (!char.IsDigit(words[0][i])) { onlyDigits = false; break; }
                }
                if (onlyDigits || IsTrailingControlSuffixWord(words[0]))
                    return "";
            }

            var outSb = new StringBuilder(32);
            for (int i = 0; i < words.Count; i++)
            {
                string w = words[i];
                if (string.IsNullOrEmpty(w)) continue;
                if (outSb.Length > 0) outSb.Append(' ');

                if (IsKnownUppercaseAcronym(w) || (w.Length >= 2 && w.Length <= 4 && string.Equals(w, w.ToUpperInvariant(), StringComparison.Ordinal) && !string.Equals(w, rawId, StringComparison.Ordinal)))
                {
                    outSb.Append(w.ToUpperInvariant());
                }
                else if (i == 0)
                {
                    outSb.Append(char.ToUpperInvariant(w[0]));
                    if (w.Length > 1)
                        outSb.Append(w.Substring(1).ToLowerInvariant());
                }
                else
                {
                    outSb.Append(w.ToLowerInvariant());
                }
            }
            return CleanHumanText(outSb.ToString());
        }

        private static string SynthesizeToolbarLabel(string name, string helpText, string autoId, string legName)
        {
            string cleanName = CleanHumanText(name);
            if (!string.IsNullOrEmpty(cleanName))
                return cleanName;

            string primaryHelp = ExtractPrimaryTooltipLine(helpText);
            if (!string.IsNullOrEmpty(primaryHelp))
                return primaryHelp;

            string humanizedId = HumanizeAutomationId(autoId);
            if (!string.IsNullOrEmpty(humanizedId))
                return humanizedId;

            string cleanLeg = CleanHumanText(legName);
            if (!string.IsNullOrEmpty(cleanLeg))
                return cleanLeg;

            return "";
        }

        private static string FormatToolbarControlRole(int ctId, bool hasToggle, bool hasSelectionItem)
        {
            switch (ctId)
            {
                case NativeUiaCom.UIA_ButtonControlTypeId:
                    return hasToggle ? "ToggleButton" : "Button";
                case NativeUiaCom.UIA_SplitButtonControlTypeId:
                    return "SplitButton";
                case NativeUiaCom.UIA_MenuItemControlTypeId:
                    return "MenuItem";
                case NativeUiaCom.UIA_TabItemControlTypeId:
                    return "TabItem";
                case NativeUiaCom.UIA_ComboBoxControlTypeId:
                    return "ComboBox";
                case NativeUiaCom.UIA_CheckBoxControlTypeId:
                    return "CheckBox";
                case NativeUiaCom.UIA_RadioButtonControlTypeId:
                    return "RadioButton";
                case NativeUiaCom.UIA_ListItemControlTypeId:
                    return "ListItem";
                case NativeUiaCom.UIA_TreeItemControlTypeId:
                    return "TreeItem";
                case NativeUiaCom.UIA_DataItemControlTypeId:
                    return "DataItem";
                case NativeUiaCom.UIA_SliderControlTypeId:
                    return "Slider";
                case NativeUiaCom.UIA_SpinnerControlTypeId:
                    return "Spinner";
                case NativeUiaCom.UIA_EditControlTypeId:
                    return "Edit";
                case NativeUiaCom.UIA_HyperlinkControlTypeId:
                    return "Hyperlink";
                case NativeUiaCom.UIA_ToolTipControlTypeId:
                    return "ToolTip";
                case NativeUiaCom.UIA_CustomControlTypeId:
                case NativeUiaCom.UIA_GroupControlTypeId:
                    if (hasToggle) return "ToggleButton";
                    if (hasSelectionItem) return "ListItem";
                    return "Custom";
                default:
                    return "Button";
            }
        }

        private static bool AriaHasFlagTrue(string ariaProps, string key)
        {
            if (string.IsNullOrEmpty(ariaProps) || string.IsNullOrEmpty(key))
                return false;
            string pattern = key + "=true";
            int idx = ariaProps.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;
            bool leftOk = (idx == 0) || ariaProps[idx - 1] == ';' || char.IsWhiteSpace(ariaProps[idx - 1]);
            int end = idx + pattern.Length;
            bool rightOk = (end >= ariaProps.Length) || ariaProps[end] == ';' || char.IsWhiteSpace(ariaProps[end]);
            return leftOk && rightOk;
        }

        private static bool TryProbeLiveToolbarPatterns(
            NativeUiaCom.IUIAutomationElement liveEl,
            out bool isSelected,
            out bool isExpanded,
            out string legDesc,
            out string legHelp,
            out string legShortcut)
        {
            isSelected = false;
            isExpanded = false;
            legDesc = "";
            legHelp = "";
            legShortcut = "";
            if (liveEl == null || TlsLivePatternProbeCacheReq == null)
                return false;

            NativeUiaCom.IUIAutomationElement snap = null;
            object selPatObj = null;
            object togPatObj = null;
            object expPatObj = null;
            object legPatObj = null;
            try
            {
                snap = liveEl.BuildUpdatedCache(TlsLivePatternProbeCacheReq);
                if (snap == null) return false;

                try
                {
                    selPatObj = snap.GetCachedPattern(NativeUiaCom.UIA_SelectionItemPatternId);
                    var selPat = selPatObj as NativeUiaCom.IUIAutomationSelectionItemPattern;
                    if (selPat != null && selPat.CachedIsSelected != 0)
                        isSelected = true;
                }
                catch { }

                try
                {
                    togPatObj = snap.GetCachedPattern(NativeUiaCom.UIA_TogglePatternId);
                    var togPat = togPatObj as NativeUiaCom.IUIAutomationTogglePattern;
                    if (togPat != null && togPat.CachedToggleState == 1)
                        isSelected = true;
                }
                catch { }

                try
                {
                    expPatObj = snap.GetCachedPattern(NativeUiaCom.UIA_ExpandCollapsePatternId);
                    var expPat = expPatObj as NativeUiaCom.IUIAutomationExpandCollapsePattern;
                    if (expPat != null && expPat.CachedExpandCollapseState == 1)
                        isExpanded = true;
                }
                catch { }

                try
                {
                    legPatObj = snap.GetCachedPattern(NativeUiaCom.UIA_LegacyIAccessiblePatternId);
                    var legPat = legPatObj as NativeUiaCom.IUIAutomationLegacyIAccessiblePattern;
                    if (legPat != null)
                    {
                        uint st = legPat.CachedState;
                        if ((st & (0x02u | 0x08u | 0x10u)) != 0)
                            isSelected = true;
                        legDesc = legPat.CachedDescription ?? "";
                        legHelp = legPat.CachedHelp ?? "";
                        legShortcut = legPat.CachedKeyboardShortcut ?? "";
                    }
                }
                catch { }

                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                NativeUiaCom.SafeRelease(legPatObj);
                NativeUiaCom.SafeRelease(expPatObj);
                NativeUiaCom.SafeRelease(togPatObj);
                NativeUiaCom.SafeRelease(selPatObj);
                NativeUiaCom.SafeRelease(snap);
            }
        }

        private static bool IsPopupOrTooltipWindowClass(string cls)
        {
            if (string.IsNullOrEmpty(cls)) return false;
            if (string.Equals(cls, "SysShadow", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "MsoCommandBarShadow", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "IME", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "MSCTFIME UI", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (string.Equals(cls, "#32768", StringComparison.Ordinal) ||
                string.Equals(cls, "tooltips_class32", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "XamlExplorerHostIslandWindow", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "PopupHost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "Xaml_WindowedPopupClass", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "QTipLabel", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "OfficeTooltip", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return cls.IndexOf("PopupWindowSiteBridge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   cls.IndexOf("ToolTip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   cls.IndexOf("Popup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   cls.IndexOf("Flyout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   cls.IndexOf("DropDown", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   cls.IndexOf("ContextMenu", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsSystemPopupOrTooltipClass(string cls)
        {
            if (string.IsNullOrEmpty(cls)) return false;
            return string.Equals(cls, "#32768", StringComparison.Ordinal) ||
                   string.Equals(cls, "tooltips_class32", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cls, "XamlExplorerHostIslandWindow", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cls, "PopupHost", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cls, "Xaml_WindowedPopupClass", StringComparison.OrdinalIgnoreCase) ||
                   cls.IndexOf("PopupWindowSiteBridge", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsInTreePopupContainer(int ctId, string clsName, string autoId, bool insidePopupRoot)
        {
            if (ctId == NativeUiaCom.UIA_ToolTipControlTypeId ||
                ctId == NativeUiaCom.UIA_MenuControlTypeId)
            {
                return true;
            }
            if (!string.IsNullOrEmpty(clsName))
            {
                if (clsName.IndexOf("MenuFlyoutPresenter", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clsName.IndexOf("FlyoutPresenter", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clsName.IndexOf("TeachingTip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clsName.IndexOf("ToolTip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clsName.IndexOf("ContextMenu", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (insidePopupRoot && string.Equals(clsName, "Popup", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            if (!string.IsNullOrEmpty(autoId))
            {
                if (autoId.IndexOf("TeachingTip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    autoId.IndexOf("FlyoutPresenter", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static void AddOrUpdateDetectedPopup(
            List<DetectedPopupInfo> popups,
            IntPtr hwnd,
            string className,
            int x,
            int y,
            int w,
            int h,
            string title,
            bool isTopLevelHwnd)
        {
            if (w < 12 || h < 10) return;
            string cleanTitle = CleanHumanText(title);
            for (int i = 0; i < popups.Count; i++)
            {
                DetectedPopupInfo ex = popups[i];
                if (Math.Abs(ex.X - x) <= 8 &&
                    Math.Abs(ex.Y - y) <= 8 &&
                    Math.Abs(ex.W - w) <= 12 &&
                    Math.Abs(ex.H - h) <= 12)
                {
                    if (string.IsNullOrEmpty(ex.Title) && !string.IsNullOrEmpty(cleanTitle))
                        ex.Title = cleanTitle;
                    return;
                }
            }
            var info = new DetectedPopupInfo();
            info.Hwnd = hwnd;
            info.ClassName = className ?? "";
            info.X = x;
            info.Y = y;
            info.W = w;
            info.H = h;
            info.Title = cleanTitle;
            info.IsTopLevelHwnd = isTopLevelHwnd;
            popups.Add(info);
        }

        private static List<DetectedPopupInfo> DetectTopLevelOpenPopups(
            IntPtr targetHwnd,
            RECT targetRect,
            bool hasTargetRect,
            uint rawTargetPid,
            uint resolvedTargetPid)
        {
            var popups = new List<DetectedPopupInfo>(4);
            int vx, vy, vw, vh;
            GetVirtualScreenBounds(out vx, out vy, out vw, out vh);

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (hWnd == targetHwnd) return true;
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || IsWindowCloaked(hWnd))
                    return true;
                if (IsSpacediveWindow(hWnd))
                    return true;

                string cls = GetWindowClass(hWnd);
                if (string.Equals(cls, "SysShadow", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cls, "MsoCommandBarShadow", StringComparison.OrdinalIgnoreCase) ||
                    cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                {
                    return true;
                }

                RECT r;
                if (!GetWindowRect(hWnd, out r))
                    return true;
                int pw = r.Right - r.Left;
                int ph = r.Bottom - r.Top;
                if (pw < 12 || ph < 10)
                    return true;
                // Exclude windows completely outside the virtual desktop or full-screen desktop overlays
                if (r.Right <= vx || r.Bottom <= vy || r.Left >= vx + vw || r.Top >= vy + vh)
                    return true;
                if (pw >= (int)(vw * 0.96) && ph >= (int)(vh * 0.94))
                    return true;

                uint wPid;
                GetWindowThreadProcessId(hWnd, out wPid);
                IntPtr owner = GetWindow(hWnd, GW_OWNER);
                IntPtr ownerRoot = owner != IntPtr.Zero ? GetAncestor(owner, GA_ROOT) : IntPtr.Zero;
                uint style = unchecked((uint)GetWindowLongW(hWnd, GWL_STYLE));
                uint exStyle = unchecked((uint)GetWindowLongW(hWnd, GWL_EXSTYLE));

                bool isPopupStyle = (style & WS_POPUP) != 0;
                bool isTopmostOrNoAct = (exStyle & (WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0;
                bool sameOwnerOrPid =
                    (targetHwnd != IntPtr.Zero && (owner == targetHwnd || ownerRoot == targetHwnd)) ||
                    (wPid != 0 && (wPid == rawTargetPid || wPid == resolvedTargetPid));

                bool isPopupCls = IsPopupOrTooltipWindowClass(cls);
                bool isSysPopupCls = IsSystemPopupOrTooltipClass(cls);
                bool isModalOwnedDialog = string.Equals(cls, "#32770", StringComparison.Ordinal) && sameOwnerOrPid;

                bool nearTarget = true;
                if (hasTargetRect)
                {
                    nearTarget =
                        r.Right >= targetRect.Left - 120 &&
                        r.Left <= targetRect.Right + 120 &&
                        r.Bottom >= targetRect.Top - 120 &&
                        r.Top <= targetRect.Bottom + 160;
                }

                bool match = false;
                if (string.Equals(cls, "#32768", StringComparison.Ordinal) ||
                    string.Equals(cls, "tooltips_class32", StringComparison.OrdinalIgnoreCase))
                {
                    match = true;
                }
                else if (sameOwnerOrPid && (isPopupCls || isModalOwnedDialog || (isPopupStyle && (isTopmostOrNoAct || owner == targetHwnd))))
                {
                    match = true;
                }
                else if (isSysPopupCls && isTopmostOrNoAct && nearTarget && pw <= 1400 && ph <= 1100)
                {
                    match = true;
                }

                if (match)
                {
                    string title = ReadWindowTextHungSafe(hWnd, 8);
                    if (!IsIgnoredShellWindow(hWnd, title, cls))
                    {
                        AddOrUpdateDetectedPopup(popups, hWnd, cls, r.Left, r.Top, pw, ph, title, true);
                    }
                }
                return true;
            }, IntPtr.Zero);

            return popups;
        }

        private static bool IsCaptionChromeControl(string autoId, string clsName, string label, int ex, int ey, int ew, int eh, RECT winRect)
        {
            if ((ey - winRect.Top) > 84 || ew > 120 || eh > 76)
                return false;
            bool nearTopRight = ex >= (winRect.Right - 280);
            if (!string.IsNullOrEmpty(clsName) && clsName.IndexOf("CaptionButton", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (!string.IsNullOrEmpty(autoId))
            {
                if (string.Equals(autoId, "Minimize", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(autoId, "Maximize", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(autoId, "Restore", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(autoId, "Close", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(autoId, "MinimizeButton", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(autoId, "MaximizeButton", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(autoId, "CloseButton", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            if (nearTopRight && !string.IsNullOrEmpty(label))
            {
                if (string.Equals(label, "Minimize", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "Maximize", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "Restore", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "Close", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void PeekCachedChildLabelsAndCount(
            NativeUiaCom.IUIAutomationElement parent,
            int maxDepth,
            List<object> toRelease,
            ref string rescuedName,
            ref string rescuedHelp,
            out int interactiveChildCount)
        {
            interactiveChildCount = 0;
            if (parent == null || maxDepth <= 0) return;

            NativeUiaCom.IUIAutomationElementArray kids = null;
            try { kids = parent.GetCachedChildren(); }
            catch { return; }
            if (kids == null) return;
            toRelease.Add(kids);

            int len = 0;
            try { len = kids.Length; } catch { return; }
            int cap = Math.Min(len, 10);

            for (int i = 0; i < cap; i++)
            {
                NativeUiaCom.IUIAutomationElement ch = null;
                try { ch = kids.GetElement(i); } catch { continue; }
                if (ch == null) continue;
                toRelease.Add(ch);

                bool isPwd = false;
                int ctId = 0;
                try
                {
                    isPwd = ch.CachedIsPassword != 0;
                    ctId = ch.CachedControlType;
                }
                catch { continue; }
                if (isPwd) continue;

                if (ctId == NativeUiaCom.UIA_ButtonControlTypeId ||
                    ctId == NativeUiaCom.UIA_SplitButtonControlTypeId ||
                    ctId == NativeUiaCom.UIA_MenuItemControlTypeId ||
                    ctId == NativeUiaCom.UIA_TabItemControlTypeId ||
                    ctId == NativeUiaCom.UIA_RadioButtonControlTypeId ||
                    ctId == NativeUiaCom.UIA_CheckBoxControlTypeId ||
                    ctId == NativeUiaCom.UIA_ComboBoxControlTypeId ||
                    ctId == NativeUiaCom.UIA_ListItemControlTypeId)
                {
                    interactiveChildCount++;
                }

                if (string.IsNullOrEmpty(rescuedName))
                {
                    string cn = "";
                    try { cn = CleanHumanText(ch.CachedName ?? ""); } catch { }
                    if (!string.IsNullOrEmpty(cn))
                        rescuedName = cn;
                }

                if (string.IsNullOrEmpty(rescuedHelp))
                {
                    string chHelp = "";
                    try { chHelp = CleanHumanText(ch.CachedHelpText ?? ""); } catch { }
                    if (string.IsNullOrEmpty(chHelp))
                        chHelp = CleanHumanText(GetCachedStringProp(ch, NativeUiaCom.UIA_FullDescriptionPropertyId));
                    if (!string.IsNullOrEmpty(chHelp))
                        rescuedHelp = chHelp;
                }

                if (maxDepth > 1 && (string.IsNullOrEmpty(rescuedName) || string.IsNullOrEmpty(rescuedHelp)))
                {
                    int subInteractive;
                    PeekCachedChildLabelsAndCount(ch, maxDepth - 1, toRelease, ref rescuedName, ref rescuedHelp, out subInteractive);
                    interactiveChildCount += subInteractive;
                }
            }
        }

        private static bool IsToolbarControlCandidate(
            int ctId,
            bool hasInvoke,
            bool hasToggle,
            bool hasSelectionItem,
            bool hasExpandCollapse,
            bool isSelected,
            int interactiveChildCount,
            int ew,
            int eh,
            int winW,
            int winH)
        {
            if (ew < 8 || eh < 8) return false;
            int maxW = Math.Max(640, (int)(winW * 0.78));
            int maxH = Math.Max(280, (int)(winH * 0.62));
            if (ew > maxW || eh > maxH) return false;

            switch (ctId)
            {
                case NativeUiaCom.UIA_ButtonControlTypeId:
                case NativeUiaCom.UIA_SplitButtonControlTypeId:
                case NativeUiaCom.UIA_MenuItemControlTypeId:
                case NativeUiaCom.UIA_TabItemControlTypeId:
                case NativeUiaCom.UIA_ComboBoxControlTypeId:
                case NativeUiaCom.UIA_CheckBoxControlTypeId:
                case NativeUiaCom.UIA_RadioButtonControlTypeId:
                case NativeUiaCom.UIA_ListItemControlTypeId:
                case NativeUiaCom.UIA_ToolTipControlTypeId:
                    return true;
                case NativeUiaCom.UIA_TreeItemControlTypeId:
                case NativeUiaCom.UIA_DataItemControlTypeId:
                case NativeUiaCom.UIA_SliderControlTypeId:
                case NativeUiaCom.UIA_SpinnerControlTypeId:
                    return ew <= 480 && eh <= 140;
                case NativeUiaCom.UIA_HyperlinkControlTypeId:
                    return ew <= 360 && eh <= 96;
                case NativeUiaCom.UIA_EditControlTypeId:
                    return ew <= 420 && eh <= 76;
                case NativeUiaCom.UIA_CustomControlTypeId:
                case NativeUiaCom.UIA_GroupControlTypeId:
                    if (interactiveChildCount >= 2)
                        return false; // Skip ribbon group containers wrapping multiple buttons
                    if (ew > 480 || eh > 160)
                        return false;
                    return hasInvoke || hasToggle || hasSelectionItem || hasExpandCollapse || isSelected;
                default:
                    return false;
            }
        }

        private static bool WalkToolbarCachedSubtree(
            NativeUiaCom.IUIAutomation uia,
            IntPtr rootHwnd,
            bool useRawView,
            bool useFastWebReq,
            bool rootIsPopup,
            RECT mainWinRect,
            string region,
            int topH,
            int leftW,
            int rightW,
            Stopwatch sw,
            long deadlineMs,
            List<DetectedPopupInfo> detectedPopups,
            List<ToolbarItemCandidate> candidates,
            List<int[]> outPwdRects)
        {
            if (uia == null || rootHwnd == IntPtr.Zero || IsHungAppWindow(rootHwnd))
                return false;
            if (sw.ElapsedMilliseconds >= deadlineMs)
                return false;

            NativeUiaCom.IUIAutomationCacheRequest req = useRawView
                ? TlsPopupRawSubtreeCacheReq
                : (useFastWebReq ? (TlsToolbarFastWebCacheReq ?? TlsToolbarSubtreeCacheReq) : TlsToolbarSubtreeCacheReq);
            if (req == null) return false;

            NativeUiaCom.IUIAutomationElement cachedRoot = null;
            var toRelease = new List<object>(256);
            try
            {
                cachedRoot = uia.ElementFromHandleBuildCache(rootHwnd, req);
                if (cachedRoot == null)
                    return false;
                toRelease.Add(cachedRoot);

                // Never discard an already-completed single-RPC cache at visited==0; allow at least 65ms of local RAM traversal!
                long inMemoryWalkLimitMs = Math.Max(deadlineMs, sw.ElapsedMilliseconds + 65);

                int winW = Math.Max(320, mainWinRect.Right - mainWinRect.Left);
                int winH = Math.Max(240, mainWinRect.Bottom - mainWinRect.Top);

                var queue = new Queue<ToolbarBfsNode>(256);
                var start = new ToolbarBfsNode();
                start.Element = cachedRoot;
                start.Depth = 0;
                start.InPopup = rootIsPopup;
                start.InExplicitToolbar = false;
                start.InsidePopupRoot = false;
                queue.Enqueue(start);

                int maxDepth = useRawView ? 20 : 28;
                int maxVisited = useRawView ? 1200 : 4800;
                int visited = 0;

                while (queue.Count > 0 && visited < maxVisited)
                {
                    if (visited > 0 && (visited & 63) == 0 && sw.ElapsedMilliseconds >= inMemoryWalkLimitMs)
                        break;

                    ToolbarBfsNode cur = queue.Dequeue();
                    if (cur.Depth >= maxDepth) continue;

                    NativeUiaCom.IUIAutomationElementArray kids = null;
                    try { kids = cur.Element.GetCachedChildren(); }
                    catch { continue; }
                    if (kids == null) continue;
                    toRelease.Add(kids);

                    int count = 0;
                    try { count = kids.Length; } catch { continue; }

                    for (int i = 0; i < count && visited < maxVisited; i++)
                    {
                        visited++;
                        NativeUiaCom.IUIAutomationElement child = null;
                        try { child = kids.GetElement(i); } catch { continue; }
                        if (child == null) continue;
                        toRelease.Add(child);

                        int ctId = 0;
                        string rawName = "";
                        string autoId = "";
                        string rawHelp = "";
                        string clsName = "";
                        string accel = "";
                        string accessKey = "";
                        bool enabled = true;
                        bool offscreen = false;
                        bool isPwd = false;
                        IntPtr nativeNh = IntPtr.Zero;
                        int ex = 0, ey = 0, ew = 0, eh = 0;
                        bool hasRect = false;

                        try
                        {
                            ctId = child.CachedControlType;
                            rawName = child.CachedName ?? "";
                            autoId = child.CachedAutomationId ?? "";
                            rawHelp = child.CachedHelpText ?? "";
                            clsName = child.CachedClassName ?? "";
                            accel = child.CachedAcceleratorKey ?? "";
                            accessKey = child.CachedAccessKey ?? "";
                            enabled = child.CachedIsEnabled != 0;
                            offscreen = child.CachedIsOffscreen != 0;
                            isPwd = child.CachedIsPassword != 0;
                            nativeNh = child.CachedNativeWindowHandle;
                            hasRect = TryUnpackTagRect(child.CachedBoundingRectangle, out ex, out ey, out ew, out eh);
                        }
                        catch { continue; }

                        if (isPwd)
                        {
                            if (!offscreen && hasRect && ew > 1 && eh > 1 && outPwdRects != null)
                                AddUniquePwdRect(outPwdRects, ex, ey, ew, eh);
                            continue;
                        }

                        bool isPopupRootNode =
                            cur.InsidePopupRoot ||
                            string.Equals(clsName, "PopupRoot", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(autoId, "PopupRoot", StringComparison.OrdinalIgnoreCase);

                        bool nodeIsInTreePopup = IsInTreePopupContainer(ctId, clsName, autoId, cur.InsidePopupRoot);
                        bool childInPopup = cur.InPopup || nodeIsInTreePopup;

                        if (nodeIsInTreePopup && !offscreen && hasRect && ew >= 14 && eh >= 12)
                        {
                            bool fullWinOverlay = (ew >= (int)(winW * 0.92) && eh >= (int)(winH * 0.90));
                            if (!fullWinOverlay)
                            {
                                IntPtr popHwnd = nativeNh != IntPtr.Zero ? nativeNh : rootHwnd;
                                string popCls = !string.IsNullOrEmpty(clsName) ? clsName : (ctId == NativeUiaCom.UIA_ToolTipControlTypeId ? "ToolTip" : "Menu");
                                AddOrUpdateDetectedPopup(detectedPopups, popHwnd, popCls, ex, ey, ew, eh, rawName, false);
                            }
                        }

                        bool childInExplicitToolbar =
                            cur.InExplicitToolbar ||
                            ctId == NativeUiaCom.UIA_ToolBarControlTypeId ||
                            ctId == NativeUiaCom.UIA_MenuBarControlTypeId ||
                            ctId == NativeUiaCom.UIA_TabControlTypeId ||
                            (!string.IsNullOrEmpty(clsName) &&
                             (clsName.IndexOf("Ribbon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              clsName.IndexOf("CommandBar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              clsName.IndexOf("ToolBar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              clsName.IndexOf("MenuBar", StringComparison.OrdinalIgnoreCase) >= 0));

                        if (!offscreen && hasRect && ew >= 8 && eh >= 8)
                        {
                            // Fast spatial pre-filter: skip 11-property COM Variant unpacking on out-of-band leaf controls
                            bool canMatchBand = true;
                            if (!childInPopup && !childInExplicitToolbar && ctId != NativeUiaCom.UIA_ToolTipControlTypeId && region != "all")
                            {
                                int midX = ex + ew / 2;
                                int midY = ey + eh / 2;
                                if (region == "popup")
                                    canMatchBand = false;
                                else if (region == "top")
                                    canMatchBand = midY <= (mainWinRect.Top + topH + 32);
                                else if (region == "left")
                                    canMatchBand = midX <= (mainWinRect.Left + leftW + 32);
                                else if (region == "right")
                                    canMatchBand = midX >= (mainWinRect.Right - rightW - 32);
                                else // "auto"
                                    canMatchBand = (midY <= (mainWinRect.Top + topH + 32)) || (midX <= (mainWinRect.Left + leftW + 32));
                            }

                            if (canMatchBand)
                            {
                            bool hasInvoke = GetCachedBoolProp(child, NativeUiaCom.UIA_IsInvokePatternAvailablePropertyId);
                            bool hasToggle = GetCachedBoolProp(child, NativeUiaCom.UIA_IsTogglePatternAvailablePropertyId);
                            bool hasSelect = GetCachedBoolProp(child, NativeUiaCom.UIA_IsSelectionItemPatternAvailablePropertyId);
                            bool hasExpand = GetCachedBoolProp(child, NativeUiaCom.UIA_IsExpandCollapsePatternAvailablePropertyId);

                            bool selItemSelected = GetCachedBoolProp(child, NativeUiaCom.UIA_SelectionItemIsSelectedPropertyId);
                            int toggleState = GetCachedIntProp(child, NativeUiaCom.UIA_ToggleToggleStatePropertyId, 0);
                            int expandState = GetCachedIntProp(child, NativeUiaCom.UIA_ExpandCollapseExpandCollapseStatePropertyId, 0);
                            uint legState = unchecked((uint)GetCachedIntProp(child, NativeUiaCom.UIA_LegacyIAccessibleStatePropertyId, 0));
                            string ariaProps = GetCachedStringProp(child, NativeUiaCom.UIA_AriaPropertiesPropertyId);

                            bool isSelected =
                                selItemSelected ||
                                (toggleState == 1) ||
                                ((legState & (0x02u | 0x08u | 0x10u)) != 0) ||
                                AriaHasFlagTrue(ariaProps, "selected") ||
                                AriaHasFlagTrue(ariaProps, "pressed") ||
                                AriaHasFlagTrue(ariaProps, "checked");

                            bool isExpanded =
                                (expandState == 1) ||
                                AriaHasFlagTrue(ariaProps, "expanded");

                            string rescuedName = "";
                            string rescuedHelp = "";
                            int interactiveKids = 0;
                            if (ctId == NativeUiaCom.UIA_CustomControlTypeId ||
                                ctId == NativeUiaCom.UIA_GroupControlTypeId ||
                                ctId == NativeUiaCom.UIA_ToolTipControlTypeId ||
                                string.IsNullOrEmpty(CleanHumanText(rawName)) ||
                                string.IsNullOrEmpty(CleanHumanText(rawHelp)))
                            {
                                PeekCachedChildLabelsAndCount(child, 2, toRelease, ref rescuedName, ref rescuedHelp, out interactiveKids);
                            }

                            if (IsToolbarControlCandidate(ctId, hasInvoke, hasToggle, hasSelect, hasExpand, isSelected, interactiveKids, ew, eh, winW, winH))
                            {
                                string cleanName = CleanHumanText(rawName);
                                if (string.IsNullOrEmpty(cleanName) && !string.IsNullOrEmpty(rescuedName))
                                    cleanName = rescuedName;

                                string helpText = CleanHumanText(rawHelp);
                                if (string.IsNullOrEmpty(helpText))
                                    helpText = CleanHumanText(GetCachedStringProp(child, NativeUiaCom.UIA_FullDescriptionPropertyId));
                                if (string.IsNullOrEmpty(helpText))
                                    helpText = CleanHumanText(GetCachedStringProp(child, NativeUiaCom.UIA_LegacyIAccessibleDescriptionPropertyId));
                                if (string.IsNullOrEmpty(helpText))
                                    helpText = CleanHumanText(GetCachedStringProp(child, NativeUiaCom.UIA_LegacyIAccessibleHelpPropertyId));
                                if (string.IsNullOrEmpty(helpText) && !string.IsNullOrEmpty(rescuedHelp) && !string.Equals(rescuedHelp, cleanName, StringComparison.OrdinalIgnoreCase))
                                    helpText = rescuedHelp;

                                string finalAccel = CleanHumanText(accel);
                                if (string.IsNullOrEmpty(finalAccel))
                                    finalAccel = CleanHumanText(accessKey);
                                if (string.IsNullOrEmpty(finalAccel))
                                    finalAccel = CleanHumanText(GetCachedStringProp(child, NativeUiaCom.UIA_LegacyIAccessibleKeyboardShortcutPropertyId));

                                string legName = GetCachedStringProp(child, NativeUiaCom.UIA_LegacyIAccessibleNamePropertyId);
                                string synthLabel = SynthesizeToolbarLabel(cleanName, helpText, autoId, legName);

                                // Include labeled controls (name, help_text, or humanized/non-empty automation_id) PLUS compact icon-only buttons for hover_probe
                                bool hasAnyMetadata =
                                    !string.IsNullOrEmpty(synthLabel) ||
                                    !string.IsNullOrEmpty(autoId) ||
                                    !string.IsNullOrEmpty(helpText) ||
                                    isSelected;
                                bool isCompactIconBtn =
                                    enabled &&
                                    (ctId == NativeUiaCom.UIA_ButtonControlTypeId ||
                                     ctId == NativeUiaCom.UIA_SplitButtonControlTypeId ||
                                     ctId == NativeUiaCom.UIA_RadioButtonControlTypeId ||
                                     ctId == NativeUiaCom.UIA_TabItemControlTypeId ||
                                     ctId == NativeUiaCom.UIA_MenuItemControlTypeId) &&
                                    ew >= 12 && ew <= 160 && eh >= 12 && eh <= 130;

                                if (ctId == NativeUiaCom.UIA_ToolTipControlTypeId && string.IsNullOrEmpty(synthLabel))
                                {
                                    // Skip empty tooltip shells with zero text
                                }
                                else if (hasAnyMetadata || isCompactIconBtn)
                                {
                                    var item = new ToolbarItemCandidate();
                                    item.Name = cleanName;
                                    item.HelpText = helpText;
                                    item.AutomationId = (autoId ?? "").Trim();
                                    item.Accelerator = finalAccel;
                                    item.Role = FormatToolbarControlRole(ctId, hasToggle, hasSelect);
                                    item.Label = synthLabel;
                                    item.IsSelected = isSelected;
                                    item.IsExpanded = isExpanded;
                                    item.Enabled = enabled;
                                    item.InPopup = childInPopup;
                                    item.InExplicitToolbar = childInExplicitToolbar;
                                    item.IsCaptionChrome = !childInPopup && IsCaptionChromeControl(item.AutomationId, clsName, synthLabel, ex, ey, ew, eh, mainWinRect);
                                    item.X = ex;
                                    item.Y = ey;
                                    item.W = ew;
                                    item.H = eh;

                                    if (item.InPopup || ctId == NativeUiaCom.UIA_ToolTipControlTypeId)
                                        item.PriorityTier = 0;
                                    else if (item.IsSelected || item.IsExpanded)
                                        item.PriorityTier = 1;
                                    else if (item.IsCaptionChrome)
                                        item.PriorityTier = 4;
                                    else if (!string.IsNullOrEmpty(item.Label))
                                        item.PriorityTier = 2;
                                    else
                                        item.PriorityTier = 3;

                                    candidates.Add(item);

                                    if (rootIsPopup && !string.IsNullOrEmpty(synthLabel))
                                    {
                                        for (int pIdx = 0; pIdx < detectedPopups.Count; pIdx++)
                                        {
                                            if (detectedPopups[pIdx].Hwnd == rootHwnd && string.IsNullOrEmpty(detectedPopups[pIdx].Title))
                                            {
                                                detectedPopups[pIdx].Title = synthLabel;
                                                break;
                                            }
                                        }
                                    }
                                }
                            }
                            }
                        }

                        if (cur.Depth + 1 < maxDepth)
                        {
                            var next = new ToolbarBfsNode();
                            next.Element = child;
                            next.Depth = cur.Depth + 1;
                            next.InPopup = childInPopup;
                            next.InExplicitToolbar = childInExplicitToolbar;
                            next.InsidePopupRoot = isPopupRootNode;
                            queue.Enqueue(next);
                        }
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                for (int i = toRelease.Count - 1; i >= 0; i--)
                {
                    NativeUiaCom.SafeRelease(toRelease[i]);
                }
            }
        }

        private static string NormalizeToolbarRegion(string raw)
        {
            string r = (raw ?? "").Trim().ToLowerInvariant();
            if (r == "top" || r == "ribbon" || r == "toolbar" || r == "menubar" || r == "header")
                return "top";
            if (r == "left" || r == "sidebar" || r == "palette" || r == "rail")
                return "left";
            if (r == "right" || r == "inspector" || r == "properties")
                return "right";
            if (r == "popup" || r == "flyout" || r == "menu" || r == "dropdown" || r == "context")
                return "popup";
            if (r == "all" || r == "full" || r == "window")
                return "all";
            return "auto";
        }

        private static bool ItemMatchesPopupBounds(ToolbarItemCandidate it, List<DetectedPopupInfo> popups)
        {
            if (it.InPopup) return true;
            int cx = it.X + it.W / 2;
            int cy = it.Y + it.H / 2;
            for (int i = 0; i < popups.Count; i++)
            {
                DetectedPopupInfo p = popups[i];
                if (cx >= p.X - 4 && cx <= p.X + p.W + 4 &&
                    cy >= p.Y - 4 && cy <= p.Y + p.H + 4)
                {
                    it.InPopup = true;
                    if (it.PriorityTier > 0) it.PriorityTier = 0;
                    return true;
                }
            }
            return false;
        }

        private static int ScoreToolbarCandidateQuality(ToolbarItemCandidate it)
        {
            int s = 0;
            if (it.IsSelected) s += 40;
            if (it.IsExpanded) s += 20;
            if (!string.IsNullOrEmpty(it.Label)) s += 16;
            if (!string.IsNullOrEmpty(it.HelpText)) s += 10;
            if (!string.IsNullOrEmpty(it.AutomationId)) s += 8;
            if (!string.IsNullOrEmpty(it.Accelerator)) s += 4;
            if (!string.Equals(it.Role, "Custom", StringComparison.Ordinal)) s += 6;
            return s;
        }

        internal static JsonObj HandleInspectToolbar(string id, Dictionary<string, object> req)
        {
            Stopwatch sw = Stopwatch.StartNew();
            const long HardDeadlineMs = 320;

            string rawRegion = GetString(req, "region", "");
            if (string.IsNullOrEmpty(rawRegion))
            {
                string tCandidate = GetString(req, "target", "").Trim().ToLowerInvariant();
                if (tCandidate == "auto" || tCandidate == "top" || tCandidate == "left" ||
                    tCandidate == "right" || tCandidate == "popup" || tCandidate == "all" ||
                    tCandidate == "ribbon" || tCandidate == "toolbar" || tCandidate == "menubar" ||
                    tCandidate == "flyout" || tCandidate == "menu" || tCandidate == "dropdown")
                {
                    rawRegion = tCandidate;
                }
            }
            string region = NormalizeToolbarRegion(rawRegion);

            int maxItems = HasNumber(req, "max_items")
                ? GetInt(req, "max_items", 48)
                : (HasNumber(req, "limit") ? GetInt(req, "limit", 48) : 48);
            if (maxItems < 1) maxItems = 1;
            if (maxItems > 80) maxItems = 80;

            long requestedHwndVal = GetLong(req, "hwnd", 0L);
            IntPtr targetHwnd = IntPtr.Zero;
            if (requestedHwndVal != 0)
            {
                targetHwnd = new IntPtr(requestedHwndVal);
            }
            else
            {
                string winFilter = GetString(req, "app", "");
                if (string.IsNullOrEmpty(winFilter)) winFilter = GetString(req, "window", "");
                if (string.IsNullOrEmpty(winFilter)) winFilter = GetString(req, "target2", "");
                if (!string.IsNullOrEmpty(winFilter))
                {
                    string matchedTitle;
                    targetHwnd = FindExistingMatchingWindow(winFilter, true, out matchedTitle);
                }
                if (targetHwnd == IntPtr.Zero)
                {
                    targetHwnd = GetRealForegroundWindow();
                }
            }

            if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd) || IsSpacediveWindow(targetHwnd))
            {
                List<object> emptyPwds = ScanAllVisiblePasswordRects(IntPtr.Zero, null);
                return MakeOk(id)
                    .Add("hwnd", 0L)
                    .Add("app", "")
                    .Add("title", "")
                    .Add("region", region)
                    .Add("window_rect", new List<object>(4) { 0, 0, 0, 0 })
                    .Add("crop_rect_phys", new List<object>(4) { 0, 0, 0, 0 })
                    .Add("open_popups", new List<object>(0))
                    .Add("active_tools", new List<object>(0))
                    .Add("items", new List<object>(0))
                    .Add("count", 0)
                    .Add("secure_rects", emptyPwds)
                    .Add("elapsed_ms", (int)sw.ElapsedMilliseconds);
            }

            RECT winRect;
            bool hasWinRect = GetVisiblePhysicalWindowRect(targetHwnd, out winRect);
            int wx = hasWinRect ? winRect.Left : 0;
            int wy = hasWinRect ? winRect.Top : 0;
            int ww = hasWinRect ? Math.Max(1, winRect.Right - winRect.Left) : 1280;
            int wh = hasWinRect ? Math.Max(1, winRect.Bottom - winRect.Top) : 800;

            uint rawPid = 0;
            GetWindowThreadProcessId(targetHwnd, out rawPid);
            uint resolvedPid = rawPid;
            string appName = ResolveWindowProcessBaseName(targetHwnd, ref resolvedPid);
            string winTitle = GetWindowTitle(targetHwnd);

            // Step A: Open Popup / Flyout / ContextMenu / Tooltip Priority Detection
            List<DetectedPopupInfo> detectedPopups = DetectTopLevelOpenPopups(targetHwnd, winRect, hasWinRect, rawPid, resolvedPid);

            // Discover composite child HWNDs (WinUI 3 DesktopWindowXamlSource / DesktopChildSiteBridge / Chromium render widget)
            var compositeChildren = new List<IntPtr>(4);
            IntPtr chromiumRenderChild = IntPtr.Zero;
            try
            {
                EnumChildWindows(targetHwnd, delegate(IntPtr ch, IntPtr lp)
                {
                    if (!IsWindowVisible(ch)) return true;
                    string ccls = GetWindowClass(ch);
                    if (IsCompositeContentChildClass(ccls))
                    {
                        compositeChildren.Add(ch);
                        if (chromiumRenderChild == IntPtr.Zero &&
                            ccls.IndexOf("Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            chromiumRenderChild = ch;
                        }
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }

            NativeUiaCom.IUIAutomation uia = GetNativeUia();
            if (uia != null && chromiumRenderChild != IntPtr.Zero && !ProbedChromiumHwnds.Contains(chromiumRenderChild))
            {
                if (ProbedChromiumHwnds.Count > 128) ProbedChromiumHwnds.Clear();
                ProbedChromiumHwnds.Add(chromiumRenderChild);
                RECT rrc;
                if (GetWindowRect(chromiumRenderChild, out rrc) && (rrc.Right - rrc.Left) > 40 && (rrc.Bottom - rrc.Top) > 40)
                {
                    var pt = new NativeUiaCom.tagPOINT();
                    pt.x = rrc.Left + (rrc.Right - rrc.Left) / 2;
                    pt.y = rrc.Top + Math.Min(48, (rrc.Bottom - rrc.Top) / 4);
                    NativeUiaCom.IUIAutomationElement pe = null;
                    try { pe = uia.ElementFromPoint(pt); } catch { }
                    finally { NativeUiaCom.SafeRelease(pe); }
                }
            }

            // Band geometry thresholds (top 28% min 260px, left 18% min 180px, right 24% min 240px)
            int topH = Math.Min(wh, Math.Max(260, (int)Math.Round(wh * 0.28)));
            int leftW = Math.Min(ww, Math.Max(180, (int)Math.Round(ww * 0.18)));
            int rightW = Math.Min(ww, Math.Max(240, (int)Math.Round(ww * 0.24)));

            var rawCandidates = new List<ToolbarItemCandidate>(128);
            var targetPwdRects = new List<int[]>(4);

            if (uia != null)
            {
                // 1. Walk open top-level popup/flyout/menu/tooltip HWNDs FIRST using RawViewCondition
                bool hasChromiumChild = (chromiumRenderChild != IntPtr.Zero);
                int initialPopupCount = detectedPopups.Count;
                for (int p = 0; p < initialPopupCount && sw.ElapsedMilliseconds < HardDeadlineMs; p++)
                {
                    DetectedPopupInfo pop = detectedPopups[p];
                    if (!pop.IsTopLevelHwnd || pop.Hwnd == IntPtr.Zero) continue;
                    var popPwds = new List<int[]>(2);
                    WalkToolbarCachedSubtree(
                        uia,
                        pop.Hwnd,
                        true,
                        false,
                        true,
                        winRect,
                        region,
                        topH,
                        leftW,
                        rightW,
                        sw,
                        HardDeadlineMs,
                        detectedPopups,
                        rawCandidates,
                        popPwds);
                    for (int k = 0; k < popPwds.Count; k++)
                        AddUniquePwdRect(targetPwdRects, popPwds[k][0], popPwds[k][1], popPwds[k][2], popPwds[k][3]);
                }

                // 2. Walk main targetHwnd using single-RPC ControlViewCondition cache (FastWeb Req when Chromium DOM is attached!)
                if (sw.ElapsedMilliseconds < HardDeadlineMs)
                {
                    WalkToolbarCachedSubtree(
                        uia,
                        targetHwnd,
                        false,
                        hasChromiumChild,
                        false,
                        winRect,
                        region,
                        topH,
                        leftW,
                        rightW,
                        sw,
                        HardDeadlineMs,
                        detectedPopups,
                        rawCandidates,
                        targetPwdRects);
                }

                // 3. Fallback: if any composite XAML Island / CoreWindow child HWND wasn't bridged into targetHwnd's tree, walk it directly
                for (int c = 0; c < compositeChildren.Count && sw.ElapsedMilliseconds < (HardDeadlineMs - 30); c++)
                {
                    IntPtr chHwnd = compositeChildren[c];
                    RECT cr;
                    if (!GetWindowRect(chHwnd, out cr) || (cr.Right - cr.Left) < 24 || (cr.Bottom - cr.Top) < 20)
                        continue;
                    bool hasAnyFromChild = false;
                    for (int i = 0; i < rawCandidates.Count; i++)
                    {
                        ToolbarItemCandidate cand = rawCandidates[i];
                        int cx = cand.X + cand.W / 2;
                        int cy = cand.Y + cand.H / 2;
                        if (cx >= cr.Left && cx <= cr.Right && cy >= cr.Top && cy <= cr.Bottom)
                        {
                            hasAnyFromChild = true;
                            break;
                        }
                    }
                    if (!hasAnyFromChild)
                    {
                        WalkToolbarCachedSubtree(
                            uia,
                            chHwnd,
                            false,
                            chHwnd == chromiumRenderChild,
                            false,
                            winRect,
                            region,
                            topH,
                            leftW,
                            rightW,
                            sw,
                            HardDeadlineMs,
                            detectedPopups,
                            rawCandidates,
                            targetPwdRects);
                    }
                }
            }

            int vx, vy, vw, vh;
            GetVirtualScreenBounds(out vx, out vy, out vw, out vh);

            var bandFiltered = new List<ToolbarItemCandidate>(rawCandidates.Count);
            for (int i = 0; i < rawCandidates.Count; i++)
            {
                ToolbarItemCandidate it = rawCandidates[i];
                if (it.X + it.W <= vx || it.Y + it.H <= vy || it.X >= vx + vw || it.Y >= vy + vh)
                    continue;

                bool inPopup = ItemMatchesPopupBounds(it, detectedPopups);
                int cx = it.X + it.W / 2;
                int cy = it.Y + it.H / 2;

                bool inWinBounds =
                    cx >= wx - 16 && cx <= wx + ww + 16 &&
                    cy >= wy - 16 && cy <= wy + wh + 16;

                bool inTopBand = inWinBounds && cy <= (wy + topH);
                bool inLeftBand = inWinBounds && cx <= (wx + leftW);
                bool inRightBand = inWinBounds && cx >= (wx + ww - rightW);

                bool keep = false;
                if (region == "popup")
                    keep = inPopup;
                else if (region == "top")
                    keep = inTopBand || (inPopup && cy <= wy + topH + 360);
                else if (region == "left")
                    keep = inLeftBand || (inPopup && cx <= wx + leftW + 320);
                else if (region == "right")
                    keep = inRightBand || (inPopup && cx >= wx + ww - rightW - 320);
                else if (region == "all")
                    keep = inPopup || inWinBounds;
                else // "auto"
                    keep = inPopup || inTopBand || inLeftBand || (inWinBounds && it.InExplicitToolbar);

                if (keep)
                    bandFiltered.Add(it);
            }

            // Deduplicate exact-same-rect wrapper/child pairs (±3px), keeping the richer candidate
            var deduped = new List<ToolbarItemCandidate>(bandFiltered.Count);
            for (int i = 0; i < bandFiltered.Count; i++)
            {
                ToolbarItemCandidate cand = bandFiltered[i];
                int dupIdx = -1;
                for (int j = 0; j < deduped.Count; j++)
                {
                    ToolbarItemCandidate ex = deduped[j];
                    if (Math.Abs(ex.X - cand.X) <= 3 &&
                        Math.Abs(ex.Y - cand.Y) <= 3 &&
                        Math.Abs(ex.W - cand.W) <= 4 &&
                        Math.Abs(ex.H - cand.H) <= 4)
                    {
                        dupIdx = j;
                        break;
                    }
                }
                if (dupIdx < 0)
                {
                    deduped.Add(cand);
                }
                else
                {
                    ToolbarItemCandidate prev = deduped[dupIdx];
                    if (cand.IsSelected) prev.IsSelected = true;
                    if (cand.IsExpanded) prev.IsExpanded = true;
                    if (ScoreToolbarCandidateQuality(cand) > ScoreToolbarCandidateQuality(prev))
                    {
                        if (string.IsNullOrEmpty(cand.HelpText)) cand.HelpText = prev.HelpText;
                        if (string.IsNullOrEmpty(cand.AutomationId)) cand.AutomationId = prev.AutomationId;
                        if (string.IsNullOrEmpty(cand.Accelerator)) cand.Accelerator = prev.Accelerator;
                        if (prev.IsSelected) cand.IsSelected = true;
                        if (prev.IsExpanded) cand.IsExpanded = true;
                        deduped[dupIdx] = cand;
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(prev.HelpText)) prev.HelpText = cand.HelpText;
                        if (string.IsNullOrEmpty(prev.AutomationId)) prev.AutomationId = cand.AutomationId;
                        if (string.IsNullOrEmpty(prev.Accelerator)) prev.Accelerator = cand.Accelerator;
                    }
                }
            }

            // Select top maxItems by priority tier (open_popups -> active/selected -> labeled tools -> icon-only -> window caption chrome)
            deduped.Sort(delegate(ToolbarItemCandidate a, ToolbarItemCandidate b)
            {
                int cmpTier = a.PriorityTier.CompareTo(b.PriorityTier);
                if (cmpTier != 0) return cmpTier;
                int rowA = a.Y / 18;
                int rowB = b.Y / 18;
                int cmpRow = rowA.CompareTo(rowB);
                if (cmpRow != 0) return cmpRow;
                return a.X.CompareTo(b.X);
            });

            if (deduped.Count > maxItems)
            {
                deduped.RemoveRange(maxItems, deduped.Count - maxItems);
            }

            // Sort selected items into crisp visual badge order: open popups first, then natural top-to-bottom / left-to-right reading order
            deduped.Sort(delegate(ToolbarItemCandidate a, ToolbarItemCandidate b)
            {
                if (a.InPopup != b.InPopup)
                    return a.InPopup ? -1 : 1;
                int rowA = a.Y / 18;
                int rowB = b.Y / 18;
                int cmpRow = rowA.CompareTo(rowB);
                if (cmpRow != 0) return cmpRow;
                return a.X.CompareTo(b.X);
            });

            // Compute tight padded crop_rect_phys enclosing discovered items / popup band
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            for (int i = 0; i < deduped.Count; i++)
            {
                ToolbarItemCandidate it = deduped[i];
                if (it.X < minX) minX = it.X;
                if (it.Y < minY) minY = it.Y;
                if (it.X + it.W > maxX) maxX = it.X + it.W;
                if (it.Y + it.H > maxY) maxY = it.Y + it.H;
            }
            if (region == "popup" || deduped.Count == 0)
            {
                for (int p = 0; p < detectedPopups.Count; p++)
                {
                    DetectedPopupInfo pop = detectedPopups[p];
                    if (pop.X < minX) minX = pop.X;
                    if (pop.Y < minY) minY = pop.Y;
                    if (pop.X + pop.W > maxX) maxX = pop.X + pop.W;
                    if (pop.Y + pop.H > maxY) maxY = pop.Y + pop.H;
                }
            }

            int cropX, cropY, cropW, cropH;
            if (minX < maxX && minY < maxY)
            {
                // Generous 28px top pad so #N badges drawn above the top row of ribbon icons are never clipped!
                int x1 = Math.Max(vx, minX - 20);
                int y1 = Math.Max(vy, minY - 28);
                int x2 = Math.Min(vx + vw, maxX + 20);
                int y2 = Math.Min(vy + vh, maxY + 20);
                cropX = x1;
                cropY = y1;
                cropW = Math.Max(64, Math.Min(vx + vw - cropX, x2 - x1));
                cropH = Math.Max(64, Math.Min(vy + vh - cropY, y2 - y1));
            }
            else
            {
                // Fallback band rect when 0 UIA items were exposed (e.g. pure DirectX/OpenGL custom-drawn toolbar)
                if (region == "left")
                {
                    cropX = wx; cropY = wy; cropW = leftW; cropH = wh;
                }
                else if (region == "right")
                {
                    cropX = wx + ww - rightW; cropY = wy; cropW = rightW; cropH = wh;
                }
                else if (region == "all")
                {
                    cropX = wx; cropY = wy; cropW = ww; cropH = wh;
                }
                else
                {
                    cropX = wx; cropY = wy; cropW = ww; cropH = topH;
                }
                cropX = Math.Max(vx, Math.Min(vx + vw - 64, cropX));
                cropY = Math.Max(vy, Math.Min(vy + vh - 64, cropY));
                cropW = Math.Max(64, Math.Min(vx + vw - cropX, cropW));
                cropH = Math.Max(64, Math.Min(vy + vh - cropY, cropH));
            }

            var popupsJson = new List<object>(detectedPopups.Count);
            for (int i = 0; i < detectedPopups.Count; i++)
            {
                DetectedPopupInfo pop = detectedPopups[i];
                popupsJson.Add(new JsonObj()
                    .Add("hwnd", (long)pop.Hwnd)
                    .Add("class_name", pop.ClassName ?? "")
                    .Add("rect", new List<object>(4) { pop.X, pop.Y, pop.W, pop.H })
                    .Add("title", pop.Title ?? ""));
            }

            var itemsJson = new List<object>(deduped.Count);
            var activeToolsJson = new List<object>(4);
            for (int i = 0; i < deduped.Count; i++)
            {
                ToolbarItemCandidate it = deduped[i];
                var rectList = new List<object>(4) { it.X, it.Y, it.W, it.H };
                itemsJson.Add(new JsonObj()
                    .Add("name", it.Name ?? "")
                    .Add("help_text", it.HelpText ?? "")
                    .Add("automation_id", it.AutomationId ?? "")
                    .Add("accelerator", it.Accelerator ?? "")
                    .Add("role", it.Role ?? "Button")
                    .Add("label", it.Label ?? "")
                    .Add("is_selected", it.IsSelected)
                    .Add("is_expanded", it.IsExpanded)
                    .Add("enabled", it.Enabled)
                    .Add("in_popup", it.InPopup)
                    .Add("rect", rectList)
                    .Add("rect_phys", rectList));

                if (it.IsSelected && !string.IsNullOrEmpty(it.Label))
                {
                    activeToolsJson.Add(it.Label);
                }
            }

            List<object> secureRects = ScanAllVisiblePasswordRects(targetHwnd, targetPwdRects);

            return MakeOk(id)
                .Add("hwnd", (long)targetHwnd)
                .Add("app", appName ?? "")
                .Add("title", winTitle ?? "")
                .Add("region", region)
                .Add("window_rect", new List<object>(4) { wx, wy, ww, wh })
                .Add("crop_rect_phys", new List<object>(4) { cropX, cropY, cropW, cropH })
                .Add("open_popups", popupsJson)
                .Add("active_tools", activeToolsJson)
                .Add("items", itemsJson)
                .Add("count", itemsJson.Count)
                .Add("secure_rects", secureRects)
                .Add("elapsed_ms", (int)sw.ElapsedMilliseconds);
        }

        private static double DistancePointToRect(int px, int py, int rx, int ry, int rw, int rh)
        {
            int right = rx + rw;
            int bottom = ry + rh;
            int dx = (px < rx) ? (rx - px) : ((px > right) ? (px - right) : 0);
            int dy = (py < ry) ? (ry - py) : ((py > bottom) ? (py - bottom) : 0);
            return Math.Sqrt((double)dx * dx + (double)dy * dy);
        }

        private static void AddUniqueTooltipEntry(List<object> tooltips, List<string> seenTexts, string text, int x, int y, int w, int h)
        {
            string clean = CleanHumanText(text);
            if (string.IsNullOrEmpty(clean) || w < 6 || h < 6)
                return;
            if (clean.Length > 320)
                clean = clean.Substring(0, 320).Trim();
            for (int i = 0; i < seenTexts.Count; i++)
            {
                if (string.Equals(seenTexts[i], clean, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            seenTexts.Add(clean);
            tooltips.Add(new JsonObj()
                .Add("text", clean)
                .Add("rect", new List<object>(4) { x, y, w, h }));
        }

        private static string ExtractPopupSubtreeTooltipText(
            NativeUiaCom.IUIAutomation uia,
            IntPtr popHwnd,
            out bool hasMenuItems,
            out string firstAnyText)
        {
            hasMenuItems = false;
            firstAnyText = "";
            if (uia == null || TlsPopupRawSubtreeCacheReq == null || popHwnd == IntPtr.Zero || IsHungAppWindow(popHwnd))
                return "";

            NativeUiaCom.IUIAutomationElement root = null;
            var toRelease = new List<object>(32);
            try
            {
                root = uia.ElementFromHandleBuildCache(popHwnd, TlsPopupRawSubtreeCacheReq);
                if (root == null) return "";
                toRelease.Add(root);

                var sb = new StringBuilder(128);
                var parts = new List<string>(4);
                var queue = new Queue<NativeUiaCom.IUIAutomationElement>(16);
                queue.Enqueue(root);

                int visited = 0;
                while (queue.Count > 0 && visited < 48)
                {
                    NativeUiaCom.IUIAutomationElement cur = queue.Dequeue();
                    visited++;

                    bool isPwd = false;
                    int ctId = 0;
                    string nm = "";
                    string hlp = "";
                    string cls = "";
                    try
                    {
                        isPwd = cur.CachedIsPassword != 0;
                        ctId = cur.CachedControlType;
                        nm = cur.CachedName ?? "";
                        hlp = cur.CachedHelpText ?? "";
                        cls = cur.CachedClassName ?? "";
                    }
                    catch { continue; }
                    if (isPwd) continue;

                    if (ctId == NativeUiaCom.UIA_MenuItemControlTypeId ||
                        ctId == NativeUiaCom.UIA_ListItemControlTypeId ||
                        (!string.IsNullOrEmpty(cls) && cls.IndexOf("MenuFlyoutPresenter", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        hasMenuItems = true;
                    }

                    string candidate = CleanHumanText(nm);
                    if (string.IsNullOrEmpty(candidate) && ctId == NativeUiaCom.UIA_ToolTipControlTypeId)
                        candidate = CleanHumanText(hlp);

                    if (!string.IsNullOrEmpty(candidate))
                    {
                        if (string.IsNullOrEmpty(firstAnyText))
                            firstAnyText = candidate;

                        if (ctId == NativeUiaCom.UIA_ToolTipControlTypeId ||
                            ctId == NativeUiaCom.UIA_TextControlTypeId ||
                            (!hasMenuItems && visited <= 12))
                        {
                            bool dup = false;
                            for (int p = 0; p < parts.Count; p++)
                            {
                                if (parts[p].IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    dup = true;
                                    break;
                                }
                                if (candidate.IndexOf(parts[p], StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    parts[p] = candidate;
                                    dup = true;
                                    break;
                                }
                            }
                            if (!dup && parts.Count < 4)
                                parts.Add(candidate);
                        }
                    }

                    NativeUiaCom.IUIAutomationElementArray kids = null;
                    try { kids = cur.GetCachedChildren(); } catch { continue; }
                    if (kids == null) continue;
                    toRelease.Add(kids);

                    int len = 0;
                    try { len = kids.Length; } catch { continue; }
                    for (int i = 0; i < len && visited + queue.Count < 48; i++)
                    {
                        NativeUiaCom.IUIAutomationElement ch = null;
                        try { ch = kids.GetElement(i); } catch { continue; }
                        if (ch != null)
                        {
                            toRelease.Add(ch);
                            queue.Enqueue(ch);
                        }
                    }
                }

                for (int i = 0; i < parts.Count; i++)
                {
                    if (sb.Length > 0) sb.Append(" — ");
                    sb.Append(parts[i]);
                }
                return sb.ToString();
            }
            catch
            {
                return "";
            }
            finally
            {
                for (int i = toRelease.Count - 1; i >= 0; i--)
                {
                    NativeUiaCom.SafeRelease(toRelease[i]);
                }
            }
        }

        private static List<object> ReadFastCachedSecureRects()
        {
            lock (StateCacheLock)
            {
                if (CachedState != null && CachedState.SecureRects != null)
                    return CachedState.SecureRects;
            }
            var unionRects = new List<int[]>(4);
            foreach (KeyValuePair<IntPtr, WindowPwdCacheEntry> kv in WindowPwdCache)
            {
                if (kv.Value != null && kv.Value.Rects != null)
                {
                    for (int i = 0; i < kv.Value.Rects.Count; i++)
                    {
                        int[] r = kv.Value.Rects[i];
                        AddUniquePwdRect(unionRects, r[0], r[1], r[2], r[3]);
                    }
                }
            }
            var outList = new List<object>(unionRects.Count);
            for (int i = 0; i < unionRects.Count; i++)
            {
                int[] ur = unionRects[i];
                outList.Add(new List<object>(4) { ur[0], ur[1], ur[2], ur[3] });
            }
            return outList;
        }

        internal static JsonObj HandleReadTooltips(string id, Dictionary<string, object> req)
        {
            Stopwatch sw = Stopwatch.StartNew();

            POINT curPt;
            if (!GetCursorPos(out curPt))
            {
                curPt.X = 0;
                curPt.Y = 0;
            }

            int px = HasNumber(req, "x") ? GetInt(req, "x", curPt.X) : curPt.X;
            int py = HasNumber(req, "y") ? GetInt(req, "y", curPt.Y) : curPt.Y;
            int radiusPx = HasNumber(req, "radius_px")
                ? GetInt(req, "radius_px", 320)
                : (HasNumber(req, "radius") ? GetInt(req, "radius", 320) : 320);
            if (radiusPx < 32) radiusPx = 32;
            if (radiusPx > 1200) radiusPx = 1200;

            IntPtr targetHwnd = IntPtr.Zero;
            long reqHwnd = GetLong(req, "hwnd", 0L);
            if (reqHwnd > 0)
            {
                targetHwnd = new IntPtr(reqHwnd);
            }
            else
            {
                targetHwnd = FindTopLevelNonSpacediveAtPoint(px, py);
                if (targetHwnd == IntPtr.Zero)
                    targetHwnd = GetRealForegroundWindow();
            }

            RECT targetRect = new RECT();
            bool hasTargetRect = targetHwnd != IntPtr.Zero && GetWindowRect(targetHwnd, out targetRect);
            uint rawPid = 0;
            if (targetHwnd != IntPtr.Zero)
                GetWindowThreadProcessId(targetHwnd, out rawPid);
            uint resolvedPid = rawPid;
            if (targetHwnd != IntPtr.Zero && string.Equals(GetWindowClass(targetHwnd), "ApplicationFrameHostWindow", StringComparison.OrdinalIgnoreCase))
                ResolveWindowProcessBaseName(targetHwnd, ref resolvedPid);

            List<DetectedPopupInfo> popups = DetectTopLevelOpenPopups(targetHwnd, targetRect, hasTargetRect, rawPid, resolvedPid);
            var tooltips = new List<object>(4);
            var seenTexts = new List<string>(4);
            NativeUiaCom.IUIAutomation uia = GetNativeUia();

            // 1. Fast Win32 tooltips_class32 + WinUI 3 PopupWindowSiteBridge / Qt / Chromium tooltip HWNDs near (px, py) (<1.5ms)
            for (int i = 0; i < popups.Count; i++)
            {
                DetectedPopupInfo pop = popups[i];
                double dist = DistancePointToRect(px, py, pop.X, pop.Y, pop.W, pop.H);
                bool isExplicitTipClass =
                    string.Equals(pop.ClassName, "tooltips_class32", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pop.ClassName, "QTipLabel", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pop.ClassName, "OfficeTooltip", StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(pop.ClassName) && pop.ClassName.IndexOf("ToolTip", StringComparison.OrdinalIgnoreCase) >= 0);

                if (dist <= radiusPx)
                {
                    if (!string.IsNullOrEmpty(pop.Title) && isExplicitTipClass)
                    {
                        AddUniqueTooltipEntry(tooltips, seenTexts, pop.Title, pop.X, pop.Y, pop.W, pop.H);
                        continue;
                    }

                    if (uia != null && pop.Hwnd != IntPtr.Zero && pop.W <= 960 && pop.H <= 540 && sw.ElapsedMilliseconds < 15)
                    {
                        bool hasMenuItems;
                        string firstAny;
                        string subText = ExtractPopupSubtreeTooltipText(uia, pop.Hwnd, out hasMenuItems, out firstAny);
                        if (string.IsNullOrEmpty(pop.Title) && !string.IsNullOrEmpty(firstAny))
                            pop.Title = firstAny;

                        if (!string.IsNullOrEmpty(subText) && (isExplicitTipClass || (!hasMenuItems && pop.H <= 240)))
                        {
                            AddUniqueTooltipEntry(tooltips, seenTexts, subText, pop.X, pop.Y, pop.W, pop.H);
                        }
                    }
                    else if (!string.IsNullOrEmpty(pop.Title) && pop.H <= 160 && pop.W <= 720 &&
                             !string.Equals(pop.ClassName, "#32768", StringComparison.Ordinal) &&
                             !string.Equals(pop.ClassName, "#32770", StringComparison.Ordinal))
                    {
                        AddUniqueTooltipEntry(tooltips, seenTexts, pop.Title, pop.X, pop.Y, pop.W, pop.H);
                    }
                }
            }

            // 2. Fast inline XAML PopupRoot / UIA ToolTip (50022) probe ONLY when WindowFromPoint near cursor is a popup/XAML island (avoids 6ms Blink DOM hit-test when no tooltip is open!)
            if (tooltips.Count == 0 && uia != null && TlsTooltipPointCacheReq != null && sw.ElapsedMilliseconds < 2)
            {
                POINT probeWinPt;
                probeWinPt.X = px + 10;
                probeWinPt.Y = py + 28;
                IntPtr hitHwnd = WindowFromPoint(probeWinPt);
                string hitCls = hitHwnd != IntPtr.Zero ? GetWindowClass(hitHwnd) : "";
                bool skipHeavyBlinkDom = !string.IsNullOrEmpty(hitCls) &&
                    hitCls.IndexOf("Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!skipHeavyBlinkDom)
                {
                    var pt = new NativeUiaCom.tagPOINT();
                    pt.x = probeWinPt.X;
                    pt.y = probeWinPt.Y;
                    NativeUiaCom.IUIAutomationElement hit = null;
                    try
                    {
                        hit = uia.ElementFromPointBuildCache(pt, TlsTooltipPointCacheReq);
                        if (hit != null && !IsSpacedivePid((uint)hit.CachedProcessId) && hit.CachedIsPassword == 0 && hit.CachedIsOffscreen == 0)
                        {
                            int ctId = hit.CachedControlType;
                            string cls = hit.CachedClassName ?? "";
                            string ariaRole = GetCachedStringProp(hit, NativeUiaCom.UIA_AriaRolePropertyId);
                            bool isTipEl =
                                ctId == NativeUiaCom.UIA_ToolTipControlTypeId ||
                                string.Equals(ariaRole, "tooltip", StringComparison.OrdinalIgnoreCase) ||
                                (!string.IsNullOrEmpty(cls) &&
                                 (cls.IndexOf("ToolTip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  cls.IndexOf("TeachingTip", StringComparison.OrdinalIgnoreCase) >= 0));

                            if (isTipEl)
                            {
                                int tx, ty, tw, th;
                                if (TryUnpackTagRect(hit.CachedBoundingRectangle, out tx, out ty, out tw, out th) &&
                                    tw >= 8 && th >= 8 &&
                                    DistancePointToRect(px, py, tx, ty, tw, th) <= radiusPx)
                                {
                                    string tipTxt = CleanHumanText(hit.CachedName ?? "");
                                    if (string.IsNullOrEmpty(tipTxt))
                                        tipTxt = CleanHumanText(hit.CachedHelpText ?? "");
                                    if (string.IsNullOrEmpty(tipTxt))
                                        tipTxt = CleanHumanText(GetCachedStringProp(hit, NativeUiaCom.UIA_FullDescriptionPropertyId));
                                    if (!string.IsNullOrEmpty(tipTxt))
                                    {
                                        AddUniqueTooltipEntry(tooltips, seenTexts, tipTxt, tx, ty, tw, th);
                                        AddOrUpdateDetectedPopup(popups, targetHwnd, !string.IsNullOrEmpty(cls) ? cls : "ToolTip", tx, ty, tw, th, tipTxt, false);
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        NativeUiaCom.SafeRelease(hit);
                    }
                }
            }

            var popupsJson = new List<object>(popups.Count);
            for (int i = 0; i < popups.Count; i++)
            {
                DetectedPopupInfo pop = popups[i];
                popupsJson.Add(new JsonObj()
                    .Add("hwnd", (long)pop.Hwnd)
                    .Add("class_name", pop.ClassName ?? "")
                    .Add("rect", new List<object>(4) { pop.X, pop.Y, pop.W, pop.H })
                    .Add("title", pop.Title ?? ""));
            }

            return MakeOk(id)
                .Add("x", px)
                .Add("y", py)
                .Add("radius_px", radiusPx)
                .Add("tooltips", tooltips)
                .Add("open_popups", popupsJson)
                .Add("secure_rects", ReadFastCachedSecureRects())
                .Add("elapsed_ms", (int)sw.ElapsedMilliseconds);
        }

        // ------------------------------------------------------------------
        // Post-Action State Snapshot & 60ms Auto-Escalation Ladder
        // ------------------------------------------------------------------
        private struct PreActionSnapshot
        {
            public long UiGen;
            public IntPtr TopHwnd;
            public string TopTitle;
            public IntPtr FgHwnd;
            public bool HasToggle;
            public ToggleState Toggle;
            public bool HasSelected;
            public bool IsSelected;
            public bool HasExpand;
            public ExpandCollapseState Expand;
            public bool HasValue;
            public string Value;
            public bool HasFocus;
            public string Name;
            public bool Enabled;
        }

        private static PreActionSnapshot CapturePreActionSnapshot(AutomationElement el, IntPtr topHwnd)
        {
            var snap = new PreActionSnapshot();
            snap.UiGen = Interlocked.Read(ref UiGeneration);
            snap.TopHwnd = topHwnd;
            snap.TopTitle = topHwnd != IntPtr.Zero ? GetWindowTitle(topHwnd) : "";
            snap.FgHwnd = GetForegroundWindow();

            if (el != null)
            {
                try { snap.HasFocus = el.Current.HasKeyboardFocus; } catch { }
                try { snap.Name = el.Current.Name ?? ""; } catch { }
                try { snap.Enabled = el.Current.IsEnabled; } catch { }

                try
                {
                    object pat;
                    if (el.TryGetCurrentPattern(TogglePattern.Pattern, out pat) && pat != null)
                    {
                        snap.Toggle = ((TogglePattern)pat).Current.ToggleState;
                        snap.HasToggle = true;
                    }
                }
                catch { }

                try
                {
                    object pat;
                    if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat) && pat != null)
                    {
                        snap.IsSelected = ((SelectionItemPattern)pat).Current.IsSelected;
                        snap.HasSelected = true;
                    }
                }
                catch { }

                try
                {
                    object pat;
                    if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pat) && pat != null)
                    {
                        snap.Expand = ((ExpandCollapsePattern)pat).Current.ExpandCollapseState;
                        snap.HasExpand = true;
                    }
                }
                catch { }

                try
                {
                    object pat;
                    if (el.TryGetCurrentPattern(ValuePattern.Pattern, out pat) && pat != null)
                    {
                        snap.Value = ((ValuePattern)pat).Current.Value ?? "";
                        snap.HasValue = true;
                    }
                }
                catch { }
            }
            return snap;
        }

        private static bool HasPostActionStateChanged(PreActionSnapshot pre, AutomationElement el)
        {
            if (Interlocked.Read(ref UiGeneration) != pre.UiGen)
                return true;
            if (pre.TopHwnd != IntPtr.Zero)
            {
                if (!IsWindow(pre.TopHwnd)) return true;
                if (!string.Equals(GetWindowTitle(pre.TopHwnd), pre.TopTitle, StringComparison.Ordinal))
                    return true;
            }
            if (GetForegroundWindow() != pre.FgHwnd)
                return true;

            if (el != null)
            {
                try
                {
                    if (el.Current.HasKeyboardFocus != pre.HasFocus) return true;
                    if (!string.Equals(el.Current.Name ?? "", pre.Name, StringComparison.Ordinal)) return true;
                    if (el.Current.IsEnabled != pre.Enabled) return true;

                    object pat;
                    if (pre.HasToggle && el.TryGetCurrentPattern(TogglePattern.Pattern, out pat) && pat != null)
                    {
                        if (((TogglePattern)pat).Current.ToggleState != pre.Toggle) return true;
                    }
                    if (pre.HasSelected && el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat) && pat != null)
                    {
                        if (((SelectionItemPattern)pat).Current.IsSelected != pre.IsSelected) return true;
                    }
                    if (pre.HasExpand && el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pat) && pat != null)
                    {
                        if (((ExpandCollapsePattern)pat).Current.ExpandCollapseState != pre.Expand) return true;
                    }
                    if (pre.HasValue && el.TryGetCurrentPattern(ValuePattern.Pattern, out pat) && pat != null)
                    {
                        if (!string.Equals(((ValuePattern)pat).Current.Value ?? "", pre.Value, StringComparison.Ordinal))
                            return true;
                    }
                }
                catch (ElementNotAvailableException)
                {
                    // Element disappeared (dialog closed / navigated) -> action clearly took effect!
                    return true;
                }
                catch { }
            }
            return false;
        }

        private static bool WaitActionChangeMs(PreActionSnapshot pre, AutomationElement el, int maxWaitMs)
        {
            int waited = 0;
            const int stepMs = 20;
            while (waited < maxWaitMs)
            {
                Thread.Sleep(stepMs);
                waited += stepMs;
                if (HasPostActionStateChanged(pre, el))
                    return true;
            }
            return HasPostActionStateChanged(pre, el);
        }

        private static bool TryNativeLegacyDefaultActionAt(int sx, int sy)
        {
            NativeUiaCom.IUIAutomation uia = GetNativeUia();
            if (uia == null) return false;
            NativeUiaCom.IUIAutomationElement el = null;
            object patObj = null;
            try
            {
                var pt = new NativeUiaCom.tagPOINT();
                pt.x = sx;
                pt.y = sy;
                el = uia.ElementFromPoint(pt);
                if (el == null) return false;
                if (IsSpacedivePid((uint)el.CurrentProcessId) || el.CurrentIsPassword != 0)
                    return false;
                patObj = el.GetCurrentPattern(NativeUiaCom.UIA_LegacyIAccessiblePatternId);
                var leg = patObj as NativeUiaCom.IUIAutomationLegacyIAccessiblePattern;
                if (leg != null)
                {
                    leg.DoDefaultAction();
                    return true;
                }
            }
            catch { }
            finally
            {
                NativeUiaCom.SafeRelease(patObj);
                NativeUiaCom.SafeRelease(el);
            }
            return false;
        }

        private static void PostSyntheticLeftClick(IntPtr hwnd, int sx, int sy)
        {
            if (hwnd == IntPtr.Zero) return;
            var pt = new POINT();
            pt.X = sx;
            pt.Y = sy;
            ScreenToClient(hwnd, ref pt);
            IntPtr lParam = MakeLParam(pt.X, pt.Y);
            PostMessageW(hwnd, WM_MOUSEMOVE, IntPtr.Zero, lParam);
            PostMessageW(hwnd, WM_LBUTTONDOWN, new IntPtr(MK_LBUTTON), lParam);
            PostMessageW(hwnd, WM_LBUTTONUP, IntPtr.Zero, lParam);
        }

        private static string ExecuteLeftPressWithEscalation(AutomationElement targetEl, double x, double y, bool axOnly)
        {
            int sx = (int)Math.Round(x);
            int sy = (int)Math.Round(y);
            IntPtr deepestHwnd = FindDeepestWindowAtPoint(sx, sy);
            IntPtr topHwnd = deepestHwnd != IntPtr.Zero ? GetAncestor(deepestHwnd, GA_ROOT) : IntPtr.Zero;
            if (topHwnd == IntPtr.Zero) topHwnd = deepestHwnd;

            PreActionSnapshot pre = CapturePreActionSnapshot(targetEl, topHwnd);

            bool triedInvoke = false;
            bool triedSelect = false;
            string initialMethod = null;

            if (targetEl != null)
            {
                try
                {
                    object pat;
                    if (targetEl.TryGetCurrentPattern(TogglePattern.Pattern, out pat) && pat != null)
                    {
                        ((TogglePattern)pat).Toggle();
                        if (WaitActionChangeMs(pre, targetEl, 60))
                            return "uia_toggle";
                        initialMethod = "uia_toggle";
                    }
                    else if (targetEl.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pat) && pat != null)
                    {
                        var ecp = (ExpandCollapsePattern)pat;
                        ExpandCollapseState st = ecp.Current.ExpandCollapseState;
                        if (st == ExpandCollapseState.Collapsed) ecp.Expand();
                        else if (st == ExpandCollapseState.Expanded || st == ExpandCollapseState.PartiallyExpanded) ecp.Collapse();
                        else ecp.Expand();
                        if (WaitActionChangeMs(pre, targetEl, 60))
                            return "uia_expand";
                        initialMethod = "uia_expand";
                    }
                    else if (targetEl.TryGetCurrentPattern(InvokePattern.Pattern, out pat) && pat != null)
                    {
                        triedInvoke = true;
                        ((InvokePattern)pat).Invoke();
                        if (WaitActionChangeMs(pre, targetEl, 60))
                            return "uia_invoke";
                        initialMethod = "uia_invoke";
                    }
                    else if (targetEl.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat) && pat != null)
                    {
                        triedSelect = true;
                        ((SelectionItemPattern)pat).Select();
                        if (WaitActionChangeMs(pre, targetEl, 60))
                            return "uia_select";
                        initialMethod = "uia_select";
                    }
                    else
                    {
                        ControlType ct = targetEl.Current.ControlType;
                        if (ct == ControlType.Edit || ct == ControlType.Document || ct == ControlType.ComboBox)
                        {
                            targetEl.SetFocus();
                            return "uia_focus";
                        }
                    }
                }
                catch { }
            }

            if (initialMethod == null && !axOnly && deepestHwnd != IntPtr.Zero)
            {
                PostSyntheticLeftClick(deepestHwnd, sx, sy);
                initialMethod = "postmessage_left";
                if (WaitActionChangeMs(pre, targetEl, 60))
                    return "postmessage_left";
            }

            // Escalation Ladder (60ms elapsed with zero observed state change):
            // Step 1: InvokePattern (if not tried yet)
            if (targetEl != null && !triedInvoke)
            {
                try
                {
                    object pat;
                    if (targetEl.TryGetCurrentPattern(InvokePattern.Pattern, out pat) && pat != null)
                    {
                        triedInvoke = true;
                        ((InvokePattern)pat).Invoke();
                        if (WaitActionChangeMs(pre, targetEl, 35))
                            return "uia_invoke_escalated";
                    }
                }
                catch { }
            }

            // Step 2: SelectionItemPattern -> LegacyIAccessible.DoDefaultAction
            if (targetEl != null && !triedSelect)
            {
                try
                {
                    object pat;
                    if (targetEl.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat) && pat != null)
                    {
                        triedSelect = true;
                        ((SelectionItemPattern)pat).Select();
                        if (WaitActionChangeMs(pre, targetEl, 35))
                            return "uia_select_escalated";
                    }
                }
                catch { }
            }

            if (TryNativeLegacyDefaultActionAt(sx, sy))
            {
                if (WaitActionChangeMs(pre, targetEl, 35))
                    return "uia_legacy_escalated";
            }

            // Step 3: SetFocus + PostMessageW click
            if (targetEl != null)
            {
                try { targetEl.SetFocus(); } catch { }
            }
            if (!axOnly && deepestHwnd != IntPtr.Zero)
            {
                PostSyntheticLeftClick(deepestHwnd, sx, sy);
                return initialMethod != null ? (initialMethod + "+focus_postmessage") : "focus_postmessage_escalated";
            }

            return initialMethod;
        }

        // ------------------------------------------------------------------
        // 3b. op="ax_act" (Live #N Element Re-Read, Password Guard & Direct UIA Invoke + Escalation)
        // ------------------------------------------------------------------
        private static string NormalizeSimpleAxRole(string rawRole)
        {
            if (string.IsNullOrEmpty(rawRole)) return "";
            string r = rawRole.Trim().ToLowerInvariant();
            if (r.StartsWith("ax", StringComparison.Ordinal)) r = r.Substring(2);
            if (r == "textfield" || r == "textarea" || r == "searchfield" || r == "edit") return "field";
            if (r == "row") return "listitem";
            if (r == "statictext") return "text";
            return r;
        }

        private static bool RolesCompatible(string expectedNorm, ControlType actualCt)
        {
            if (string.IsNullOrEmpty(expectedNorm)) return true;
            string actual = MapControlRole(actualCt);
            if (string.Equals(expectedNorm, actual, StringComparison.OrdinalIgnoreCase)) return true;
            if (expectedNorm == "field" && (actual == "field" || actual == "document" || actual == "combobox")) return true;
            if (expectedNorm == "listitem" && (actual == "listitem" || actual == "cell" || actual == "button")) return true;
            if (expectedNorm == "slider" && (actual == "slider" || actual == "field")) return true;
            return false;
        }

        private static AutomationElement ResolveLiveAxElement(
            double expCx,
            double expCy,
            string expRoleNorm,
            string expTitle,
            string expAutoId,
            IntPtr optionalHwnd,
            out bool hitPassword)
        {
            hitPassword = false;
            TreeWalker walker = TreeWalker.ControlViewWalker;

            // Step 1: Fast hit-test at expected center (plus up to 3 ancestor hops)
            try
            {
                AutomationElement hit = AutomationElement.FromPoint(new System.Windows.Point(expCx, expCy));
                if (hit != null && !IsSpacedivePid((uint)hit.Current.ProcessId))
                {
                    AutomationElement cur = hit;
                    AutomationElement fallbackAtPoint = null;
                    for (int hop = 0; hop < 4 && cur != null; hop++)
                    {
                        bool isPwd = false;
                        try { isPwd = cur.Current.IsPassword; } catch { }
                        if (isPwd)
                        {
                            hitPassword = true;
                            return null;
                        }
                        ControlType ct = null;
                        string nm = "";
                        string aid = "";
                        try
                        {
                            ct = cur.Current.ControlType;
                            nm = (cur.Current.Name ?? "").Trim();
                            aid = (cur.Current.AutomationId ?? "").Trim();
                        }
                        catch { break; }

                        if (fallbackAtPoint == null && IsActionableControl(ct))
                            fallbackAtPoint = cur;

                        bool idMatch = !string.IsNullOrEmpty(expAutoId) &&
                                       string.Equals(aid, expAutoId, StringComparison.OrdinalIgnoreCase);
                        // Security fix: NEVER allow reverse expTitle.IndexOf(nm) 3-char match!
                        bool titleMatch = !string.IsNullOrEmpty(expTitle) &&
                                          (string.Equals(nm, expTitle, StringComparison.OrdinalIgnoreCase) ||
                                           (expTitle.Length >= 3 && nm.IndexOf(expTitle, StringComparison.OrdinalIgnoreCase) >= 0));
                        if (idMatch || (titleMatch && RolesCompatible(expRoleNorm, ct)))
                        {
                            return cur;
                        }
                        if (string.IsNullOrEmpty(expAutoId) && string.IsNullOrEmpty(expTitle) && RolesCompatible(expRoleNorm, ct))
                        {
                            return cur;
                        }
                        AutomationElement parent = null;
                        try { parent = walker.GetParent(cur); } catch { }
                        if (parent == null || Automation.Compare(parent, AutomationElement.RootElement))
                            break;
                        cur = parent;
                    }
                    if (string.IsNullOrEmpty(expTitle) && string.IsNullOrEmpty(expAutoId) && fallbackAtPoint != null)
                        return fallbackAtPoint;
                }
            }
            catch { }

            // Step 2: Bounded target/foreground window re-scan if the element scrolled or window is occluded
            if (string.IsNullOrEmpty(expTitle) && string.IsNullOrEmpty(expAutoId))
                return null;

            IntPtr scanHwnd = (optionalHwnd != IntPtr.Zero && IsWindow(optionalHwnd)) ? optionalHwnd : GetRealForegroundWindow();
            if (scanHwnd == IntPtr.Zero || !IsWindow(scanHwnd) || IsSpacediveWindow(scanHwnd) || IsHungAppWindow(scanHwnd))
                return null;

            Stopwatch sw = Stopwatch.StartNew();
            AutomationElement bestEl = null;
            double bestScore = -1e9;
            try
            {
                var cacheReq = new CacheRequest();
                cacheReq.Add(AutomationElement.ControlTypeProperty);
                cacheReq.Add(AutomationElement.NameProperty);
                cacheReq.Add(AutomationElement.AutomationIdProperty);
                cacheReq.Add(AutomationElement.BoundingRectangleProperty);
                cacheReq.Add(AutomationElement.IsOffscreenProperty);
                cacheReq.Add(AutomationElement.IsPasswordProperty);
                cacheReq.Add(AutomationElement.NativeWindowHandleProperty);
                cacheReq.TreeFilter = Automation.ControlViewCondition;
                cacheReq.TreeScope = TreeScope.Element;

                using (cacheReq.Activate())
                {
                    var q = new Queue<BfsEntry>(128);
                    IntPtr renderChild = IntPtr.Zero;
                    EnumChildWindows(scanHwnd, delegate(IntPtr ch, IntPtr lp)
                    {
                        if (!IsWindowVisible(ch)) return true;
                        string ccls = GetWindowClass(ch);
                        if (IsCompositeContentChildClass(ccls))
                        {
                            renderChild = ch;
                            return false;
                        }
                        return true;
                    }, IntPtr.Zero);

                    bool enqueuedRender = false;
                    if (renderChild != IntPtr.Zero)
                    {
                        try
                        {
                            AutomationElement rel = AutomationElement.FromHandle(renderChild);
                            if (rel != null)
                            {
                                var re = new BfsEntry();
                                re.Element = rel;
                                re.Depth = 1;
                                q.Enqueue(re);
                                enqueuedRender = true;
                            }
                        }
                        catch { }
                    }
                    AutomationElement rootEl = AutomationElement.FromHandle(scanHwnd);
                    if (rootEl != null)
                    {
                        var rootE = new BfsEntry();
                        rootE.Element = rootEl;
                        rootE.Depth = 0;
                        q.Enqueue(rootE);
                    }

                    int visited = 0;
                    while (q.Count > 0 && visited < 1500 && sw.ElapsedMilliseconds < 110)
                    {
                        BfsEntry cur = q.Dequeue();
                        if (cur.Depth >= 26) continue;
                        AutomationElementCollection kids = null;
                        try { kids = cur.Element.FindAll(TreeScope.Children, Condition.TrueCondition); }
                        catch { continue; }
                        if (kids == null) continue;
                        int cnt = kids.Count;
                        for (int i = 0; i < cnt && visited < 1500; i++)
                        {
                            visited++;
                            AutomationElement ch = kids[i];
                            if (ch == null) continue;
                            if (enqueuedRender)
                            {
                                try
                                {
                                    int chNh = ch.Cached.NativeWindowHandle;
                                    if (chNh != 0 && new IntPtr(chNh) == renderChild)
                                        continue;
                                }
                                catch { }
                            }

                            ControlType ct;
                            string nm, aid;
                            bool off, pwd;
                            int rx, ry, rw, rh;
                            bool hasR;
                            try
                            {
                                ct = ch.Cached.ControlType;
                                nm = (ch.Cached.Name ?? "").Trim();
                                aid = (ch.Cached.AutomationId ?? "").Trim();
                                off = ch.Cached.IsOffscreen;
                                pwd = ch.Cached.IsPassword;
                                hasR = TryUnpackRect(ch.Cached.BoundingRectangle, out rx, out ry, out rw, out rh);
                            }
                            catch { continue; }
                            if (pwd) continue;

                            if (!off && hasR && rw > 1 && rh > 1 && (IsActionableControl(ct) || ct == ControlType.Group || ct == ControlType.Custom))
                            {
                                bool idOk = !string.IsNullOrEmpty(expAutoId) &&
                                            string.Equals(aid, expAutoId, StringComparison.OrdinalIgnoreCase);
                                bool exactTitle = !string.IsNullOrEmpty(expTitle) &&
                                                  string.Equals(nm, expTitle, StringComparison.OrdinalIgnoreCase);
                                bool subTitle = !exactTitle && !string.IsNullOrEmpty(expTitle) && expTitle.Length >= 3 &&
                                                nm.IndexOf(expTitle, StringComparison.OrdinalIgnoreCase) >= 0;
                                if (idOk || exactTitle || subTitle)
                                {
                                    double cx = rx + rw * 0.5;
                                    double cy = ry + rh * 0.5;
                                    double dist = Math.Sqrt((cx - expCx) * (cx - expCx) + (cy - expCy) * (cy - expCy));
                                    if (dist <= 640.0)
                                    {
                                        double sc = (idOk ? 300.0 : 0.0) +
                                                    (exactTitle ? 220.0 : (subTitle ? 120.0 : 0.0)) +
                                                    (RolesCompatible(expRoleNorm, ct) ? 80.0 : -40.0) -
                                                    dist * 0.35;
                                        if (sc > bestScore)
                                        {
                                            bestScore = sc;
                                            bestEl = ch;
                                        }
                                    }
                                }
                            }
                            if (cur.Depth + 1 < 26)
                            {
                                var nx = new BfsEntry();
                                nx.Element = ch;
                                nx.Depth = cur.Depth + 1;
                                q.Enqueue(nx);
                            }
                        }
                    }
                }
            }
            catch { }

            return bestEl;
        }

        private static JsonObj HandleAxAct(string id, Dictionary<string, object> req)
        {
            double expX = GetDouble(req, "x", 0.0);
            double expY = GetDouble(req, "y", 0.0);
            double expW = Math.Max(2.0, GetDouble(req, "w", 20.0));
            double expH = Math.Max(2.0, GetDouble(req, "h", 20.0));
            string expRoleNorm = NormalizeSimpleAxRole(GetString(req, "role", ""));
            string expTitle = (GetString(req, "title", "") ?? "").Trim();
            string expAutoId = (GetString(req, "auto_id", "") ?? "").Trim();
            string action = (GetString(req, "action", "locate") ?? "locate").Trim().ToLowerInvariant();
            string mode = (GetString(req, "mode", "drive") ?? "drive").Trim().ToLowerInvariant();
            string text = GetString(req, "text", "");
            bool axOnly = GetBool(req, "ax_only", false);
            long reqHwndVal = GetLong(req, "hwnd", 0L);
            IntPtr optionalHwnd = reqHwndVal != 0 ? new IntPtr(reqHwndVal) : IntPtr.Zero;

            double expCx = expX + expW * 0.5;
            double expCy = expY + expH * 0.5;

            bool hitPassword;
            AutomationElement liveEl = ResolveLiveAxElement(expCx, expCy, expRoleNorm, expTitle, expAutoId, optionalHwnd, out hitPassword);
            if (hitPassword)
            {
                return MakeError(id, "off_target_element");
            }

            int rx = (int)Math.Round(expX);
            int ry = (int)Math.Round(expY);
            int rw = (int)Math.Round(expW);
            int rh = (int)Math.Round(expH);
            bool foundLive = false;

            if (liveEl != null)
            {
                if (IsElementOrAncestorPassword(liveEl))
                {
                    return MakeError(id, "off_target_element");
                }
                int lx, ly, lw, lh;
                try
                {
                    if (TryUnpackRect(liveEl.Current.BoundingRectangle, out lx, out ly, out lw, out lh) && lw > 1 && lh > 1)
                    {
                        rx = lx; ry = ly; rw = lw; rh = lh;
                        foundLive = true;
                    }
                }
                catch { }
            }

            double rcx = rx + rw * 0.5;
            double rcy = ry + rh * 0.5;

            if (action == "locate" || mode == "guide" || mode == "dry-run")
            {
                return MakeAxActReply(id, foundLive, false, "locate", rx, ry, rw, rh, rcx, rcy);
            }

            if (action == "focus")
            {
                if (liveEl != null)
                {
                    try
                    {
                        liveEl.SetFocus();
                        return MakeAxActReply(id, foundLive, true, "uia_focus", rx, ry, rw, rh, rcx, rcy);
                    }
                    catch { }
                }
                if (axOnly)
                {
                    return MakeError(id, "ax_focus_failed");
                }
                return MakeAxActReply(id, foundLive, false, "fallback_coord", rx, ry, rw, rh, rcx, rcy);
            }

            if (mode == "drive")
            {
                if (axOnly && liveEl == null)
                {
                    return MakeError(id, "ax_focus_failed");
                }
                if (axOnly && action == "set_value" && liveEl != null)
                {
                    try
                    {
                        liveEl.SetFocus();
                        return MakeAxActReply(id, foundLive, false, "uia_focused_for_drive", rx, ry, rw, rh, rcx, rcy);
                    }
                    catch
                    {
                        return MakeError(id, "ax_focus_failed");
                    }
                }
                return MakeAxActReply(id, foundLive, false, "drive_coord", rx, ry, rw, rh, rcx, rcy);
            }

            // Background mode direct execution (zero cursor movement) with 60ms post-action escalation!
            if (action == "press")
            {
                if (axOnly && liveEl == null)
                {
                    return MakeError(id, "ax_focus_failed");
                }
                string method = ExecuteLeftPressWithEscalation(liveEl, rcx, rcy, axOnly);
                if (string.IsNullOrEmpty(method))
                {
                    if (axOnly) return MakeError(id, "ax_focus_failed");
                    return MakeError(id, "no_target_window");
                }
                return MakeAxActReply(id, foundLive, true, method, rx, ry, rw, rh, rcx, rcy);
            }

            if (action == "set_value")
            {
                if (liveEl != null)
                {
                    if (IsElementOrAncestorPassword(liveEl))
                    {
                        return MakeError(id, "off_target_element");
                    }
                    try { liveEl.SetFocus(); } catch { }
                    if (text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
                    {
                        try
                        {
                            object vpObj;
                            if (liveEl.TryGetCurrentPattern(ValuePattern.Pattern, out vpObj) && vpObj != null)
                            {
                                var vp = (ValuePattern)vpObj;
                                if (!vp.Current.IsReadOnly)
                                {
                                    vp.SetValue(text);
                                    return MakeAxActReply(id, foundLive, true, "uia_value", rx, ry, rw, rh, rcx, rcy);
                                }
                            }
                        }
                        catch { }
                    }
                }
                if (axOnly)
                {
                    return MakeError(id, "ax_focus_failed");
                }
                var typeReq = new Dictionary<string, object>();
                typeReq["x"] = rcx;
                typeReq["y"] = rcy;
                typeReq["text"] = text;
                JsonObj bgRes = HandleBgType(id, typeReq);
                for (int i = 0; i < bgRes.Fields.Count; i++)
                {
                    if (bgRes.Fields[i].Key == "ok" && bgRes.Fields[i].Value is bool && !(bool)bgRes.Fields[i].Value)
                        return bgRes;
                }
                return MakeAxActReply(id, foundLive, true, "bg_type_fallback", rx, ry, rw, rh, rcx, rcy);
            }

            return MakeAxActReply(id, foundLive, false, "noop", rx, ry, rw, rh, rcx, rcy);
        }

        private static JsonObj MakeAxActReply(
            string id,
            bool foundLive,
            bool performed,
            string method,
            int rx,
            int ry,
            int rw,
            int rh,
            double rcx,
            double rcy)
        {
            return MakeOk(id)
                .Add("found", foundLive)
                .Add("performed", performed)
                .Add("method", method ?? "locate")
                .Add("x", rx)
                .Add("y", ry)
                .Add("w", rw)
                .Add("h", rh)
                .Add("cx", Math.Round(rcx, 1))
                .Add("cy", Math.Round(rcy, 1));
        }

        // ------------------------------------------------------------------
        // Password Guard Helpers (Hoisted to Top of bg_click & bg_type)
        // ------------------------------------------------------------------
        private static bool IsHwndPasswordControl(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                string cls = GetWindowClass(hwnd);
                if (cls.IndexOf("Edit", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    int style = GetWindowLongW(hwnd, GWL_STYLE);
                    if ((style & ES_PASSWORD) != 0)
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static bool IsElementOrAncestorPassword(AutomationElement el)
        {
            if (el == null) return false;
            try
            {
                TreeWalker walker = TreeWalker.ControlViewWalker;
                AutomationElement cur = el;
                for (int hop = 0; hop < 3 && cur != null; hop++)
                {
                    try
                    {
                        if (cur.Current.IsPassword) return true;
                    }
                    catch { }
                    try
                    {
                        int nh = cur.Current.NativeWindowHandle;
                        if (nh != 0 && IsHwndPasswordControl(new IntPtr(nh)))
                            return true;
                    }
                    catch { }
                    AutomationElement parent = null;
                    try { parent = walker.GetParent(cur); } catch { }
                    if (parent == null || Automation.Compare(parent, AutomationElement.RootElement))
                        break;
                    cur = parent;
                }
            }
            catch { }
            return false;
        }

        // ------------------------------------------------------------------
        // 4. op="bg_click" (Zero physical cursor movement + Password Guard + 60ms Escalation)
        // ------------------------------------------------------------------
        private static IntPtr MakeLParam(int loWord, int hiWord)
        {
            int packed = ((hiWord & 0xFFFF) << 16) | (loWord & 0xFFFF);
            return new IntPtr(packed);
        }

        private static bool PointInRect(int x, int y, RECT r)
        {
            return x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
        }

        private static IntPtr FindTopLevelNonSpacediveAtPoint(int sx, int sy)
        {
            var pt = new POINT();
            pt.X = sx;
            pt.Y = sy;
            IntPtr hit = WindowFromPoint(pt);
            if (hit != IntPtr.Zero && !IsSpacediveWindow(hit))
                return hit;

            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || IsWindowCloaked(hWnd))
                    return true;
                if (IsSpacediveWindow(hWnd))
                    return true;
                RECT r;
                if (!GetWindowRect(hWnd, out r) || !PointInRect(sx, sy, r))
                    return true;
                string cls = GetWindowClass(hWnd);
                if (cls == "WorkerW" || cls == "Progman")
                    return true;
                found = hWnd;
                return false;
            }, IntPtr.Zero);

            return found;
        }

        private static IntPtr FindDeepestWindowAtPoint(int sx, int sy)
        {
            IntPtr cur = FindTopLevelNonSpacediveAtPoint(sx, sy);
            if (cur == IntPtr.Zero) return IntPtr.Zero;

            uint flags = CWP_SKIPINVISIBLE | CWP_SKIPDISABLED | CWP_SKIPTRANSPARENT;
            for (int guard = 0; guard < 24; guard++)
            {
                var clientPt = new POINT();
                clientPt.X = sx;
                clientPt.Y = sy;
                if (!ScreenToClient(cur, ref clientPt)) break;
                IntPtr child = ChildWindowFromPointEx(cur, clientPt, flags);
                if (child == IntPtr.Zero || child == cur)
                {
                    child = ChildWindowFromPointEx(cur, clientPt, CWP_SKIPINVISIBLE);
                }
                if (child == IntPtr.Zero || child == cur)
                    break;
                cur = child;
            }

            IntPtr bestChild = cur;
            long bestArea = long.MaxValue;
            RECT curRect;
            if (GetWindowRect(cur, out curRect) && PointInRect(sx, sy, curRect))
            {
                bestArea = (long)Math.Max(1, curRect.Right - curRect.Left) * Math.Max(1, curRect.Bottom - curRect.Top);
            }

            EnumChildWindows(cur, delegate(IntPtr childHwnd, IntPtr lParam)
            {
                if (!IsWindowVisible(childHwnd) || !IsWindowEnabled(childHwnd))
                    return true;
                RECT cr;
                if (!GetWindowRect(childHwnd, out cr) || !PointInRect(sx, sy, cr))
                    return true;
                long w = Math.Max(1, cr.Right - cr.Left);
                long h = Math.Max(1, cr.Bottom - cr.Top);
                long area = w * h;
                if (area > 0 && area <= bestArea)
                {
                    bestArea = area;
                    bestChild = childHwnd;
                }
                return true;
            }, IntPtr.Zero);

            return bestChild;
        }

        private static AutomationElement ResolveActionableCandidateAtPoint(double x, double y, out bool hitPassword)
        {
            hitPassword = false;
            try
            {
                AutomationElement el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                if (el == null) return null;
                uint pid = (uint)el.Current.ProcessId;
                if (IsSpacedivePid(pid)) return null;

                TreeWalker walker = TreeWalker.ControlViewWalker;
                AutomationElement candidate = el;

                for (int hop = 0; hop < 3 && candidate != null; hop++)
                {
                    bool isPwd = false;
                    try { isPwd = candidate.Current.IsPassword; } catch { }
                    if (isPwd)
                    {
                        hitPassword = true;
                        return null;
                    }

                    object pat;
                    if ((candidate.TryGetCurrentPattern(InvokePattern.Pattern, out pat) && pat != null) ||
                        (candidate.TryGetCurrentPattern(TogglePattern.Pattern, out pat) && pat != null) ||
                        (candidate.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat) && pat != null) ||
                        (candidate.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pat) && pat != null))
                    {
                        return candidate;
                    }

                    ControlType ct = candidate.Current.ControlType;
                    if (ct == ControlType.Edit || ct == ControlType.Document || ct == ControlType.ComboBox)
                    {
                        return candidate;
                    }

                    if (ct != ControlType.Text && ct != ControlType.Image && ct != ControlType.Custom && ct != ControlType.Group)
                        break;

                    AutomationElement parent = walker.GetParent(candidate);
                    if (parent == null || Automation.Compare(parent, AutomationElement.RootElement))
                        break;
                    int px, py, pw, ph;
                    if (!TryUnpackRect(parent.Current.BoundingRectangle, out px, out py, out pw, out ph) || pw > 700 || ph > 240)
                        break;
                    candidate = parent;
                }
                return el;
            }
            catch { }
            return null;
        }

        private static string TryUiaSingleLeftAction(double x, double y, out bool hitPassword)
        {
            AutomationElement candidate = ResolveActionableCandidateAtPoint(x, y, out hitPassword);
            if (hitPassword) return null;
            return ExecuteLeftPressWithEscalation(candidate, x, y, false);
        }

        private static JsonObj HandleBgClick(string id, Dictionary<string, object> req)
        {
            double x = GetDouble(req, "x", 0.0);
            double y = GetDouble(req, "y", 0.0);
            string button = (GetString(req, "button", "left") ?? "left").Trim().ToLowerInvariant();
            int count = Math.Max(1, GetInt(req, "count", 1));

            int sx = (int)Math.Round(x);
            int sy = (int)Math.Round(y);
            IntPtr hwnd = FindDeepestWindowAtPoint(sx, sy);
            if (IsHwndPasswordControl(hwnd))
            {
                return MakeError(id, "off_target_element");
            }

            if (button == "left" && count == 1)
            {
                bool hitPwd;
                string uiaMethod = TryUiaSingleLeftAction(x, y, out hitPwd);
                if (hitPwd)
                {
                    return MakeError(id, "off_target_element");
                }
                if (!string.IsNullOrEmpty(uiaMethod))
                {
                    return MakeOk(id).Add("method", uiaMethod);
                }
            }
            else
            {
                // Always enforce IsPassword refusal even on double/right/middle clicks!
                bool hitPwdOther;
                ResolveActionableCandidateAtPoint(x, y, out hitPwdOther);
                if (hitPwdOther)
                {
                    return MakeError(id, "off_target_element");
                }
            }

            if (hwnd == IntPtr.Zero)
            {
                return MakeError(id, "no_target_window");
            }

            var pt = new POINT();
            pt.X = sx;
            pt.Y = sy;
            ScreenToClient(hwnd, ref pt);
            IntPtr lParam = MakeLParam(pt.X, pt.Y);

            string method;
            if (button == "right")
            {
                if (count >= 2)
                {
                    PostMessageW(hwnd, WM_RBUTTONDOWN, new IntPtr(MK_RBUTTON), lParam);
                    PostMessageW(hwnd, WM_RBUTTONUP, IntPtr.Zero, lParam);
                    PostMessageW(hwnd, WM_RBUTTONDBLCLK, new IntPtr(MK_RBUTTON), lParam);
                    PostMessageW(hwnd, WM_RBUTTONUP, IntPtr.Zero, lParam);
                    method = "postmessage_right_dblclk";
                }
                else
                {
                    PostMessageW(hwnd, WM_RBUTTONDOWN, new IntPtr(MK_RBUTTON), lParam);
                    PostMessageW(hwnd, WM_RBUTTONUP, IntPtr.Zero, lParam);
                    method = "postmessage_right";
                }
            }
            else if (button == "middle")
            {
                PostMessageW(hwnd, WM_MBUTTONDOWN, new IntPtr(MK_MBUTTON), lParam);
                PostMessageW(hwnd, WM_MBUTTONUP, IntPtr.Zero, lParam);
                method = "postmessage_middle";
            }
            else if (count >= 2)
            {
                PostMessageW(hwnd, WM_MOUSEMOVE, IntPtr.Zero, lParam);
                PostMessageW(hwnd, WM_LBUTTONDOWN, new IntPtr(MK_LBUTTON), lParam);
                PostMessageW(hwnd, WM_LBUTTONUP, IntPtr.Zero, lParam);
                Thread.Sleep(25);
                PostMessageW(hwnd, WM_LBUTTONDBLCLK, new IntPtr(MK_LBUTTON), lParam);
                PostMessageW(hwnd, WM_LBUTTONUP, IntPtr.Zero, lParam);
                method = "postmessage_dblclk";
            }
            else
            {
                PostSyntheticLeftClick(hwnd, sx, sy);
                method = "postmessage_left";
            }

            return MakeOk(id).Add("method", method);
        }

        // ------------------------------------------------------------------
        // 5. op="bg_type" (Hoisted IsPassword Refusal + Silent WM_CHAR / ValuePattern)
        // ------------------------------------------------------------------
        private static IntPtr ResolveFocusedTargetHwnd()
        {
            try
            {
                AutomationElement focused = AutomationElement.FocusedElement;
                if (focused != null)
                {
                    uint fPid = (uint)focused.Current.ProcessId;
                    if (!IsSpacedivePid(fPid))
                    {
                        int nh = focused.Current.NativeWindowHandle;
                        if (nh != 0)
                            return new IntPtr(nh);
                    }
                }
            }
            catch { }

            IntPtr fg = GetRealForegroundWindow();
            if (fg == IntPtr.Zero) return IntPtr.Zero;

            uint pid;
            uint tid = GetWindowThreadProcessId(fg, out pid);
            if (tid != 0)
            {
                var gti = new GUITHREADINFO();
                gti.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (GetGUIThreadInfo(tid, ref gti))
                {
                    if (gti.hwndFocus != IntPtr.Zero) return gti.hwndFocus;
                    if (gti.hwndCaret != IntPtr.Zero) return gti.hwndCaret;
                    if (gti.hwndActive != IntPtr.Zero) return gti.hwndActive;
                }
            }

            IntPtr editChild = IntPtr.Zero;
            EnumChildWindows(fg, delegate(IntPtr child, IntPtr lParam)
            {
                if (!IsWindowVisible(child)) return true;
                string cls = GetWindowClass(child);
                if (cls.IndexOf("RichEdit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    string.Equals(cls, "Edit", StringComparison.OrdinalIgnoreCase) ||
                    cls.IndexOf("Scintilla", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cls.IndexOf("Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    editChild = child;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            return editChild != IntPtr.Zero ? editChild : fg;
        }

        private static JsonObj HandleBgType(string id, Dictionary<string, object> req)
        {
            string text = GetString(req, "text", "");
            bool replace = GetBool(req, "replace", false);
            bool hasCoords = HasNumber(req, "x") && HasNumber(req, "y");

            AutomationElement targetEl = null;
            IntPtr targetHwnd = IntPtr.Zero;

            if (hasCoords)
            {
                double x = GetDouble(req, "x", 0.0);
                double y = GetDouble(req, "y", 0.0);
                try
                {
                    AutomationElement el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                    if (el != null && !IsSpacedivePid((uint)el.Current.ProcessId))
                    {
                        targetEl = el;
                        // Check IsPassword BEFORE SetFocus!
                        if (IsElementOrAncestorPassword(targetEl))
                        {
                            return MakeError(id, "off_target_element");
                        }
                        try
                        {
                            if (el.Current.IsKeyboardFocusable)
                                el.SetFocus();
                        }
                        catch { }
                        int nh = el.Current.NativeWindowHandle;
                        if (nh != 0) targetHwnd = new IntPtr(nh);
                    }
                }
                catch { }

                if (targetHwnd == IntPtr.Zero)
                {
                    targetHwnd = FindDeepestWindowAtPoint((int)Math.Round(x), (int)Math.Round(y));
                }
            }
            else
            {
                try
                {
                    AutomationElement el = AutomationElement.FocusedElement;
                    if (el != null && !IsSpacedivePid((uint)el.Current.ProcessId))
                        targetEl = el;
                }
                catch { }
                targetHwnd = ResolveFocusedTargetHwnd();
            }

            // P0 Security Fix: Hoist IsPassword check unconditionally (even when replace == false!)
            if (IsElementOrAncestorPassword(targetEl) || IsHwndPasswordControl(targetHwnd))
            {
                return MakeError(id, "off_target_element");
            }
            if (targetEl == null && targetHwnd != IntPtr.Zero && !IsHungAppWindow(targetHwnd))
            {
                try
                {
                    AutomationElement hwndEl = AutomationElement.FromHandle(targetHwnd);
                    if (IsElementOrAncestorPassword(hwndEl))
                    {
                        return MakeError(id, "off_target_element");
                    }
                }
                catch { }
            }

            if (replace && targetEl != null && text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
            {
                try
                {
                    object vpObj;
                    if (targetEl.TryGetCurrentPattern(ValuePattern.Pattern, out vpObj) && vpObj != null)
                    {
                        var vp = (ValuePattern)vpObj;
                        if (!vp.Current.IsReadOnly)
                        {
                            vp.SetValue(text);
                            return MakeOk(id).Add("method", "uia_value");
                        }
                    }
                }
                catch { }
            }

            if (targetHwnd == IntPtr.Zero)
            {
                return MakeError(id, "no_target_window");
            }

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                        continue;
                    ch = '\n';
                }

                if (ch == '\n')
                {
                    PostMessageW(targetHwnd, WM_KEYDOWN, new IntPtr(VK_RETURN), new IntPtr(0x001C0001));
                    PostMessageW(targetHwnd, WM_KEYUP, new IntPtr(VK_RETURN), unchecked(new IntPtr((int)0xC01C0001)));
                    if (i + 1 < text.Length)
                        Thread.Sleep(20);
                }
                else if (ch == '\t')
                {
                    PostMessageW(targetHwnd, WM_KEYDOWN, new IntPtr(VK_TAB), new IntPtr(0x000F0001));
                    PostMessageW(targetHwnd, WM_CHAR, new IntPtr((int)'\t'), new IntPtr(1));
                    PostMessageW(targetHwnd, WM_KEYUP, new IntPtr(VK_TAB), unchecked(new IntPtr((int)0xC00F0001)));
                }
                else
                {
                    PostMessageW(targetHwnd, WM_CHAR, new IntPtr((int)ch), new IntPtr(1));
                }
            }

            return MakeOk(id).Add("method", "postmessage_char");
        }

        // ------------------------------------------------------------------
        // 5b. op="bg_scroll" (ScrollPattern -> WM_MOUSEWHEEL / WM_MOUSEHWHEEL fallback)
        // ------------------------------------------------------------------
        private static JsonObj HandleBgScroll(string id, Dictionary<string, object> req)
        {
            double x = GetDouble(req, "x", 0.0);
            double y = GetDouble(req, "y", 0.0);
            int dx = GetInt(req, "dx", 0);
            int dy = GetInt(req, "dy", 0);

            if (!HasNumber(req, "x") || !HasNumber(req, "y"))
            {
                IntPtr fg = GetRealForegroundWindow();
                RECT r;
                if (fg != IntPtr.Zero && GetWindowRect(fg, out r))
                {
                    x = (r.Left + r.Right) * 0.5;
                    y = (r.Top + r.Bottom) * 0.5;
                }
            }

            if (dx == 0 && dy == 0)
            {
                return MakeOk(id).Add("method", "noop");
            }

            // Step 1: Try UIA ScrollPattern on element at (x, y) or scrollable ancestor
            try
            {
                AutomationElement cur = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                if (cur != null && !IsSpacedivePid((uint)cur.Current.ProcessId))
                {
                    TreeWalker walker = TreeWalker.ControlViewWalker;
                    for (int hop = 0; hop < 10 && cur != null; hop++)
                    {
                        object spObj;
                        if (cur.TryGetCurrentPattern(ScrollPattern.Pattern, out spObj) && spObj != null)
                        {
                            var sp = (ScrollPattern)spObj;
                            bool canV = dy != 0 && sp.Current.VerticallyScrollable;
                            bool canH = dx != 0 && sp.Current.HorizontallyScrollable;
                            if (canV || canH)
                            {
                                double preV = canV ? sp.Current.VerticalScrollPercent : 0.0;
                                double preH = canH ? sp.Current.HorizontalScrollPercent : 0.0;

                                bool largeV = Math.Abs(dy) >= 240;
                                bool largeH = Math.Abs(dx) >= 240;
                                int steps = Math.Max(
                                    canV ? Math.Max(1, Math.Min(10, (int)Math.Round(Math.Abs(dy) / (largeV ? 240.0 : 40.0)))) : 0,
                                    canH ? Math.Max(1, Math.Min(10, (int)Math.Round(Math.Abs(dx) / (largeH ? 240.0 : 40.0)))) : 0);

                                ScrollAmount vAmt = !canV ? ScrollAmount.NoAmount :
                                    (dy > 0 ? (largeV ? ScrollAmount.LargeIncrement : ScrollAmount.SmallIncrement)
                                            : (largeV ? ScrollAmount.LargeDecrement : ScrollAmount.SmallDecrement));
                                ScrollAmount hAmt = !canH ? ScrollAmount.NoAmount :
                                    (dx > 0 ? (largeH ? ScrollAmount.LargeIncrement : ScrollAmount.SmallIncrement)
                                            : (largeH ? ScrollAmount.LargeDecrement : ScrollAmount.SmallDecrement));

                                for (int s = 0; s < steps; s++)
                                {
                                    sp.Scroll(hAmt, vAmt);
                                }

                                double postV = canV ? sp.Current.VerticalScrollPercent : preV;
                                double postH = canH ? sp.Current.HorizontalScrollPercent : preH;
                                if (Math.Abs(postV - preV) > 0.01 || Math.Abs(postH - preH) > 0.01)
                                {
                                    return MakeOk(id).Add("method", "uia_scroll");
                                }
                                break;
                            }
                        }

                        AutomationElement parent = walker.GetParent(cur);
                        if (parent == null || Automation.Compare(parent, AutomationElement.RootElement))
                            break;
                        cur = parent;
                    }
                }
            }
            catch { }

            // Step 2: WM_MOUSEWHEEL / WM_MOUSEHWHEEL fallback
            int sx = (int)Math.Round(x);
            int sy = (int)Math.Round(y);
            IntPtr hwnd = FindDeepestWindowAtPoint(sx, sy);
            if (hwnd == IntPtr.Zero)
            {
                return MakeError(id, "no_target_window");
            }

            IntPtr lp = MakeLParam(sx, sy);
            if (dy != 0)
            {
                int linesY = -(int)Math.Round(dy / 40.0);
                if (linesY == 0) linesY = dy > 0 ? -1 : 1;
                int wheelY = Math.Max(-30000, Math.Min(30000, linesY * WHEEL_DELTA));
                IntPtr wpY = new IntPtr((wheelY & 0xFFFF) << 16);
                PostMessageW(hwnd, WM_MOUSEWHEEL, wpY, lp);
            }
            if (dx != 0)
            {
                int linesX = (int)Math.Round(dx / 40.0);
                if (linesX == 0) linesX = dx > 0 ? 1 : -1;
                int wheelX = Math.Max(-30000, Math.Min(30000, linesX * WHEEL_DELTA));
                IntPtr wpX = new IntPtr((wheelX & 0xFFFF) << 16);
                PostMessageW(hwnd, WM_MOUSEHWHEEL, wpX, lp);
            }

            return MakeOk(id).Add("method", "postmessage_wheel");
        }

        // ------------------------------------------------------------------
        // 5c. op="selected_text" (Highlighted text via TextPattern.GetSelection())
        // ------------------------------------------------------------------
        private static string TryReadTextPatternSelection(AutomationElement el)
        {
            if (el == null) return null;
            if (IsElementOrAncestorPassword(el)) return "";
            try
            {
                object tpObj;
                if (el.TryGetCurrentPattern(TextPattern.Pattern, out tpObj) && tpObj != null)
                {
                    System.Windows.Automation.Text.TextPatternRange[] ranges = ((TextPattern)tpObj).GetSelection();
                    if (ranges != null && ranges.Length > 0)
                    {
                        var sb = new StringBuilder();
                        for (int i = 0; i < ranges.Length; i++)
                        {
                            if (ranges[i] == null) continue;
                            string piece = ranges[i].GetText(4096) ?? "";
                            if (piece.Length > 0)
                            {
                                if (sb.Length > 0) sb.Append('\n');
                                sb.Append(piece);
                            }
                        }
                        if (sb.Length > 4000) sb.Length = 4000;
                        return sb.ToString();
                    }
                }
            }
            catch { }
            return null;
        }

        private static string TryReadNativeTextPatternSelection(NativeUiaCom.IUIAutomationElement el)
        {
            if (el == null) return null;
            try
            {
                if (el.CachedIsPassword != 0) return "";
            }
            catch { }

            object patObj = null;
            NativeUiaCom.IUIAutomationTextRangeArray ranges = null;
            try
            {
                patObj = el.GetCurrentPattern(NativeUiaCom.UIA_TextPatternId);
                var tp = patObj as NativeUiaCom.IUIAutomationTextPattern;
                if (tp == null) return null;
                if (tp.GetSelection(out ranges) != 0 || ranges == null) return null;
                int len = 0;
                if (ranges.get_Length(out len) != 0 || len <= 0) return "";

                var sb = new StringBuilder();
                int cap = Math.Min(len, 16);
                for (int i = 0; i < cap; i++)
                {
                    NativeUiaCom.IUIAutomationTextRange rng = null;
                    try
                    {
                        if (ranges.GetElement(i, out rng) == 0 && rng != null)
                        {
                            string piece;
                            if (rng.GetText(4096, out piece) == 0 && !string.IsNullOrEmpty(piece))
                            {
                                if (sb.Length > 0) sb.Append('\n');
                                sb.Append(piece);
                            }
                        }
                    }
                    finally
                    {
                        NativeUiaCom.SafeRelease(rng);
                    }
                }
                if (sb.Length > 4000) sb.Length = 4000;
                return sb.ToString();
            }
            catch
            {
                return null;
            }
            finally
            {
                NativeUiaCom.SafeRelease(ranges);
                NativeUiaCom.SafeRelease(patObj);
            }
        }

        private static JsonObj HandleSelectedText(string id, Dictionary<string, object> req)
        {
            string selected = "";
            try
            {
                NativeUiaCom.IUIAutomation uia = GetNativeUia();
                if (uia != null && TlsFocusCacheReq != null)
                {
                    if (HasNumber(req, "x") && HasNumber(req, "y"))
                    {
                        var pt = new NativeUiaCom.tagPOINT();
                        pt.x = (int)Math.Round(GetDouble(req, "x", 0.0));
                        pt.y = (int)Math.Round(GetDouble(req, "y", 0.0));
                        NativeUiaCom.IUIAutomationElement nhit = null;
                        try
                        {
                            nhit = uia.ElementFromPointBuildCache(pt, TlsFocusCacheReq);
                            if (nhit != null && nhit.CachedIsPassword == 0 && !IsSpacedivePid((uint)nhit.CachedProcessId))
                            {
                                object tpAvail = nhit.GetCachedPropertyValue(NativeUiaCom.UIA_IsTextPatternAvailablePropertyId);
                                if (tpAvail is bool && (bool)tpAvail)
                                {
                                    string s = TryReadNativeTextPatternSelection(nhit);
                                    if (!string.IsNullOrEmpty(s)) selected = s;
                                }
                            }
                        }
                        catch { }
                        finally { NativeUiaCom.SafeRelease(nhit); }
                    }

                    if (string.IsNullOrEmpty(selected))
                    {
                        IntPtr fg = GetRealForegroundWindow();
                        if (fg != IntPtr.Zero && !IsHungAppWindow(fg))
                        {
                            NativeUiaCom.IUIAutomationElement nfocus = null;
                            try
                            {
                                nfocus = uia.GetFocusedElementBuildCache(TlsFocusCacheReq);
                                if (nfocus != null && nfocus.CachedIsPassword == 0 && !IsSpacedivePid((uint)nfocus.CachedProcessId))
                                {
                                    string s = null;
                                    object tpAvail = nfocus.GetCachedPropertyValue(NativeUiaCom.UIA_IsTextPatternAvailablePropertyId);
                                    if (tpAvail is bool && (bool)tpAvail)
                                        s = TryReadNativeTextPatternSelection(nfocus);
                                    if (s != null)
                                    {
                                        selected = s;
                                    }
                                    else
                                    {
                                        var walker = uia.ControlViewWalker as NativeUiaCom.IUIAutomationTreeWalker;
                                        if (walker != null)
                                        {
                                            NativeUiaCom.IUIAutomationElement parent = null;
                                            try
                                            {
                                                parent = walker.GetParentElementBuildCache(nfocus, TlsFocusCacheReq);
                                                if (parent != null && parent.CachedIsPassword == 0)
                                                {
                                                    string ps = TryReadNativeTextPatternSelection(parent);
                                                    if (!string.IsNullOrEmpty(ps)) selected = ps;
                                                }
                                            }
                                            catch { }
                                            finally { NativeUiaCom.SafeRelease(parent); }
                                        }
                                    }
                                }
                            }
                            catch { }
                            finally { NativeUiaCom.SafeRelease(nfocus); }
                        }
                    }
                }
                else
                {
                    if (HasNumber(req, "x") && HasNumber(req, "y"))
                    {
                        double x = GetDouble(req, "x", 0.0);
                        double y = GetDouble(req, "y", 0.0);
                        AutomationElement hit = AutomationElement.FromPoint(new System.Windows.Point(x, y));
                        if (hit != null && !IsSpacedivePid((uint)hit.Current.ProcessId))
                        {
                            string s = TryReadTextPatternSelection(hit);
                            if (!string.IsNullOrEmpty(s)) selected = s;
                        }
                    }
                }
            }
            catch { }

            return MakeOk(id).Add("text", selected ?? "");
        }

        // ------------------------------------------------------------------
        // 5d. op="find_window" (Non-Activating Window Lookup for Private Mode!)
        // ------------------------------------------------------------------
        private static JsonObj HandleFindWindow(string id, Dictionary<string, object> req)
        {
            string text = GetString(req, "text", "");
            if (string.IsNullOrEmpty(text)) text = GetString(req, "target", "");
            if (string.IsNullOrEmpty(text)) text = GetString(req, "name", "");
            text = (text ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(text))
            {
                return MakeError(id, "window_not_found");
            }

            string matchedTitle;
            IntPtr hwnd = FindExistingMatchingWindow(text, true, out matchedTitle);
            if (hwnd == IntPtr.Zero)
            {
                hwnd = FindExistingMatchingWindow(text, false, out matchedTitle);
            }
            if (hwnd == IntPtr.Zero)
            {
                return MakeError(id, "window_not_found");
            }

            int wx = 0, wy = 0, ww = 0, wh = 0;
            RECT wr;
            if (GetWindowRect(hwnd, out wr))
            {
                wx = wr.Left;
                wy = wr.Top;
                ww = Math.Max(0, wr.Right - wr.Left);
                wh = Math.Max(0, wr.Bottom - wr.Top);
            }

            // NEVER call ForceForegroundWindow here — keeps window silently in background!
            return MakeOk(id)
                .Add("hwnd", (long)hwnd)
                .Add("title", matchedTitle ?? "")
                .Add("rect", new List<object>(4) { wx, wy, ww, wh })
                .Add("minimized", IsIconic(hwnd));
        }

        // ------------------------------------------------------------------
        // 6. op="open" (Locked-Down App & Folder Switcher / Launcher)
        // ------------------------------------------------------------------
        private static readonly Dictionary<string, string[]> KnownProcessStems = InitKnownProcessStems();
        private static readonly Dictionary<string, string> KnownAppAliases = InitKnownAppAliases();
        private static readonly HashSet<string> BlockedFileExtensions = InitBlockedFileExtensions();

        private static HashSet<string> InitBlockedFileExtensions()
        {
            var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] exts = new string[]
            {
                ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
                ".hta", ".reg", ".msi", ".msp", ".exe", ".scr", ".com", ".pif", ".cpl", ".jar"
            };
            for (int i = 0; i < exts.Length; i++) s.Add(exts[i]);
            return s;
        }

        private static Dictionary<string, string[]> InitKnownProcessStems()
        {
            var d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            d["notepad"] = new string[] { "notepad" };
            d["calculator"] = new string[] { "calculatorapp", "calc", "win32calc" };
            d["calc"] = new string[] { "calculatorapp", "calc", "win32calc" };
            d["paint"] = new string[] { "mspaint" };
            d["mspaint"] = new string[] { "mspaint" };
            d["explorer"] = new string[] { "explorer" };
            d["file explorer"] = new string[] { "explorer" };
            d["files"] = new string[] { "explorer" };
            d["cmd"] = new string[] { "cmd" };
            d["command prompt"] = new string[] { "cmd" };
            d["powershell"] = new string[] { "powershell", "pwsh" };
            d["terminal"] = new string[] { "windowsterminal", "wt" };
            d["windows terminal"] = new string[] { "windowsterminal", "wt" };
            d["wt"] = new string[] { "windowsterminal", "wt" };
            d["settings"] = new string[] { "systemsettings" };
            d["task manager"] = new string[] { "taskmgr" };
            d["taskmgr"] = new string[] { "taskmgr" };
            d["chrome"] = new string[] { "chrome" };
            d["google chrome"] = new string[] { "chrome" };
            d["edge"] = new string[] { "msedge" };
            d["microsoft edge"] = new string[] { "msedge" };
            d["msedge"] = new string[] { "msedge" };
            d["code"] = new string[] { "code" };
            d["vscode"] = new string[] { "code" };
            d["vs code"] = new string[] { "code" };
            d["visual studio code"] = new string[] { "code" };
            d["spotify"] = new string[] { "spotify" };
            d["telegram"] = new string[] { "telegram" };
            d["discord"] = new string[] { "discord" };
            d["whatsapp"] = new string[] { "whatsapp" };
            return d;
        }

        private static Dictionary<string, string> InitKnownAppAliases()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            d["notepad"] = "notepad.exe";
            d["calculator"] = "calc.exe";
            d["calc"] = "calc.exe";
            d["paint"] = "mspaint.exe";
            d["mspaint"] = "mspaint.exe";
            d["explorer"] = "explorer.exe";
            d["file explorer"] = "explorer.exe";
            d["files"] = "explorer.exe";
            d["terminal"] = "wt.exe";
            d["windows terminal"] = "wt.exe";
            d["wt"] = "wt.exe";
            d["settings"] = "ms-settings:";
            d["windows settings"] = "ms-settings:";
            d["chrome"] = "chrome.exe";
            d["google chrome"] = "chrome.exe";
            d["edge"] = "msedge.exe";
            d["microsoft edge"] = "msedge.exe";
            d["msedge"] = "msedge.exe";
            d["code"] = "code";
            d["vscode"] = "code";
            d["vs code"] = "code";
            d["visual studio code"] = "code";
            d["control panel"] = "control.exe";
            d["snipping tool"] = "snippingtool.exe";
            return d;
        }

        internal static bool IsRefusedOpenPath(string rawText)
        {
            if (string.IsNullOrEmpty(rawText)) return false;
            string q = rawText.Trim().Trim('"');
            if (string.IsNullOrEmpty(q)) return false;

            // 1. Refuse all UNC paths (raw or after %ENV% expansion) to block SMB/NTLM hash leaks & remote execution
            if (q.StartsWith(@"\\", StringComparison.Ordinal) || q.StartsWith("//", StringComparison.Ordinal))
                return true;

            string expanded = Environment.ExpandEnvironmentVariables(q);
            if (expanded.StartsWith(@"\\", StringComparison.Ordinal) || expanded.StartsWith("//", StringComparison.Ordinal))
                return true;

            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (expanded.StartsWith(@"~\", StringComparison.Ordinal) || expanded.StartsWith("~/", StringComparison.Ordinal))
            {
                expanded = Path.Combine(userHome, expanded.Substring(2));
            }

            // Skip explicit non-drive URI schemes (handled by ValidateExplicitUriScheme)
            int colon = q.IndexOf(':');
            if (colon > 1 && q.IndexOf('\\') < 0)
            {
                bool validSchemeChars = true;
                for (int i = 0; i < colon; i++)
                {
                    char c = q[i];
                    bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                              (i > 0 && ((c >= '0' && c <= '9') || c == '+' || c == '-' || c == '.'));
                    if (!ok) { validSchemeChars = false; break; }
                }
                if (validSchemeChars)
                    return false;
            }

            // 2. Check if input is passed as a filesystem path (contains '\', '/', or drive 'X:')
            bool hasPathSyntax = q.IndexOf('\\') >= 0 || q.IndexOf('/') >= 0 ||
                                 expanded.IndexOf('\\') >= 0 || expanded.IndexOf('/') >= 0 ||
                                 (q.Length >= 2 && q[1] == ':') || (expanded.Length >= 2 && expanded[1] == ':');

            if (hasPathSyntax)
            {
                // Allow ONLY existing local directories (never file paths or executable/script paths!)
                try
                {
                    if (Path.IsPathRooted(expanded) && Directory.Exists(expanded) && !File.Exists(expanded))
                        return false;
                }
                catch { }
                return true;
            }

            // 3. Refuse bare script / installer / executable extensions (except bare allowlisted app stems without extension)
            try
            {
                string ext = Path.GetExtension(q);
                if (!string.IsNullOrEmpty(ext) && BlockedFileExtensions.Contains(ext))
                {
                    return true;
                }
            }
            catch { }

            return false;
        }

        private static string ResolveExistingDirectoryOnly(string rawText)
        {
            if (string.IsNullOrEmpty(rawText)) return null;
            string q = rawText.Trim().Trim('"');
            if (IsRefusedOpenPath(q)) return null;

            string ql = q.ToLowerInvariant();
            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            if (ql == "downloads" || ql == "download")
                return Path.Combine(userHome, "Downloads");
            if (ql == "documents" || ql == "my documents")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (ql == "desktop")
                return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (ql == "pictures" || ql == "photos")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (ql == "music")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (ql == "videos")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

            string expanded = Environment.ExpandEnvironmentVariables(q);
            if (expanded.StartsWith(@"~\", StringComparison.Ordinal) || expanded.StartsWith("~/", StringComparison.Ordinal))
            {
                expanded = Path.Combine(userHome, expanded.Substring(2));
            }

            if (expanded.StartsWith(@"\\", StringComparison.Ordinal) || expanded.StartsWith("//", StringComparison.Ordinal))
                return null;

            try
            {
                if (Path.IsPathRooted(expanded) && Directory.Exists(expanded) && !File.Exists(expanded))
                    return expanded;
            }
            catch { }

            return null;
        }

        private static bool ContainsWordIgnoreCase(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return false;
            int pos = 0;
            while (pos <= haystack.Length - needle.Length)
            {
                int idx = haystack.IndexOf(needle, pos, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return false;
                bool leftOk = (idx == 0) || !char.IsLetterOrDigit(haystack[idx - 1]);
                int end = idx + needle.Length;
                bool rightOk = (end >= haystack.Length) || !char.IsLetterOrDigit(haystack[end]);
                if (leftOk && rightOk) return true;
                pos = idx + 1;
            }
            return false;
        }

        private static IntPtr FindExistingMatchingWindow(string rawQuery, out string matchedTitle)
        {
            return FindExistingMatchingWindow(rawQuery, false, out matchedTitle);
        }

        private static IntPtr FindExistingMatchingWindow(string rawQuery, bool excludeIconic, out string matchedTitle)
        {
            matchedTitle = "";
            string q = (rawQuery ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(q)) return IntPtr.Zero;
            if (q.IndexOf('\\') >= 0 || q.IndexOf('/') >= 0) return IntPtr.Zero;
            if (q.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                q = q.Substring(0, q.Length - 4);

            string[] mappedStems;
            bool hasMappedStems = KnownProcessStems.TryGetValue(q, out mappedStems);

            IntPtr bestHwnd = IntPtr.Zero;
            string bestTitle = "";
            int bestScore = 0;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd))
                    return true;
                bool iconic = IsIconic(hWnd);
                if (excludeIconic && iconic)
                    return true;
                if (!iconic && IsWindowCloaked(hWnd))
                    return true;
                if (IsSpacediveWindow(hWnd))
                    return true;

                string title = GetWindowTitle(hWnd);
                if (string.IsNullOrEmpty(title))
                    return true;
                string cls = GetWindowClass(hWnd);
                if (IsIgnoredShellWindow(hWnd, title, cls))
                    return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                string proc = ResolveWindowProcessBaseName(hWnd, ref pid);

                if (string.Equals(proc, "explorer", StringComparison.OrdinalIgnoreCase) &&
                    cls != "CabinetWClass" && cls != "ExploreWClass")
                {
                    return true;
                }

                int score = 0;
                bool isUwpHost = string.Equals(proc, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase);

                if (hasMappedStems)
                {
                    for (int i = 0; i < mappedStems.Length; i++)
                    {
                        if (string.Equals(proc, mappedStems[i], StringComparison.OrdinalIgnoreCase))
                        {
                            score = 100;
                            break;
                        }
                    }
                    if (score == 0 && isUwpHost)
                    {
                        if (string.Equals(title, q, StringComparison.OrdinalIgnoreCase) || ContainsWordIgnoreCase(title, q))
                            score = 95;
                    }
                }
                else
                {
                    if (string.Equals(proc, q, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(title, q, StringComparison.OrdinalIgnoreCase))
                    {
                        score = 100;
                    }
                    else if (q.Length >= 3 && ContainsWordIgnoreCase(proc, q))
                    {
                        score = 90;
                    }
                    else if (q.Length >= 3 && ContainsWordIgnoreCase(title, q))
                    {
                        score = 80;
                    }
                    else if (q.Length >= 4 && title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        score = 70;
                    }
                }

                if (score > 0)
                {
                    if (!IsIconic(hWnd))
                    {
                        RECT mr;
                        if (GetWindowRect(hWnd, out mr) && (mr.Right - mr.Left) >= 64 && (mr.Bottom - mr.Top) >= 48)
                        {
                            score += 35; // Strongly prefer non-minimized windows over minimized (-32000,-32000) windows!
                        }
                    }
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestHwnd = hWnd;
                    bestTitle = title;
                    if (bestScore >= 135)
                        return false;
                }
                return true;
            }, IntPtr.Zero);

            matchedTitle = bestTitle;
            return bestHwnd;
        }

        private static void ForceForegroundWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                if (IsIconic(hwnd))
                {
                    ShowWindow(hwnd, SW_RESTORE);
                }

                if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd)
                    return;

                IntPtr curFg = GetForegroundWindow();
                if (curFg != IntPtr.Zero && IsHungAppWindow(curFg))
                {
                    BringWindowToTop(hwnd);
                    SetForegroundWindow(hwnd);
                    return;
                }

                uint curTid = GetCurrentThreadId();
                uint fgPid, targetPid;
                uint fgTid = curFg != IntPtr.Zero ? GetWindowThreadProcessId(curFg, out fgPid) : 0;
                uint targetTid = GetWindowThreadProcessId(hwnd, out targetPid);

                bool attachedFg = false;
                bool attachedTarget = false;
                try
                {
                    if (fgTid != 0 && fgTid != curTid)
                        attachedFg = AttachThreadInput(curTid, fgTid, true);
                    if (targetTid != 0 && targetTid != curTid && targetTid != fgTid)
                        attachedTarget = AttachThreadInput(curTid, targetTid, true);

                    BringWindowToTop(hwnd);
                    SetForegroundWindow(hwnd);
                }
                finally
                {
                    if (attachedTarget) AttachThreadInput(curTid, targetTid, false);
                    if (attachedFg) AttachThreadInput(curTid, fgTid, false);
                }

                if (GetForegroundWindow() != hwnd)
                {
                    SwitchToThisWindow(hwnd, true);
                }
            }
            catch { }
        }

        private static string FindExecutableInPath(string exeName)
        {
            if (string.IsNullOrEmpty(exeName)) return null;
            if (exeName.EndsWith(":", StringComparison.Ordinal)) return exeName;
            // Never accept paths with slashes or colons in FindExecutableInPath!
            if (exeName.IndexOf('\\') >= 0 || exeName.IndexOf('/') >= 0 || exeName.IndexOf(':') >= 0)
                return null;

            var candidates = new List<string>();
            if (exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(exeName);
            }
            else
            {
                candidates.Add(exeName + ".exe");
            }

            var searchDirs = new List<string>();
            try { searchDirs.Add(Environment.SystemDirectory); } catch { }
            try { searchDirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); } catch { }
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    searchDirs.Add(Path.Combine(localAppData, @"Microsoft\WindowsApps"));
                    searchDirs.Add(Path.Combine(localAppData, @"Programs\Microsoft VS Code"));
                }
            }
            catch { }

            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                if (!string.IsNullOrEmpty(pf))
                {
                    searchDirs.Add(Path.Combine(pf, @"Google\Chrome\Application"));
                    searchDirs.Add(Path.Combine(pf, @"Microsoft\Edge\Application"));
                    searchDirs.Add(Path.Combine(pf, @"Microsoft VS Code"));
                }
                if (!string.IsNullOrEmpty(pfx86))
                {
                    searchDirs.Add(Path.Combine(pfx86, @"Google\Chrome\Application"));
                    searchDirs.Add(Path.Combine(pfx86, @"Microsoft\Edge\Application"));
                }
            }
            catch { }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] parts = pathEnv.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim().Trim('"');
                if (!string.IsNullOrEmpty(p) && !p.StartsWith(@"\\", StringComparison.Ordinal))
                    searchDirs.Add(p);
            }

            for (int d = 0; d < searchDirs.Count; d++)
            {
                string dir = searchDirs[d];
                if (string.IsNullOrEmpty(dir)) continue;
                for (int c = 0; c < candidates.Count; c++)
                {
                    try
                    {
                        string full = Path.Combine(dir, candidates[c]);
                        if (File.Exists(full))
                            return full;
                    }
                    catch { }
                }
            }
            return null;
        }

        private static string LookupRegistryAppPaths(string query)
        {
            if (string.IsNullOrEmpty(query)) return null;
            if (query.IndexOf('\\') >= 0 || query.IndexOf('/') >= 0 || query.IndexOf(':') >= 0)
                return null;

            string stem = query.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? query.Substring(0, query.Length - 4)
                : query;
            string exeKey = stem + ".exe";

            RegistryKey[] roots = new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine };
            const string SubPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";

            for (int r = 0; r < roots.Length; r++)
            {
                try
                {
                    using (RegistryKey baseKey = roots[r].OpenSubKey(SubPath, false))
                    {
                        if (baseKey == null) continue;
                        using (RegistryKey sk = baseKey.OpenSubKey(exeKey, false) ?? baseKey.OpenSubKey(query, false))
                        {
                            if (sk != null)
                            {
                                string val = Convert.ToString(sk.GetValue(null), CultureInfo.InvariantCulture);
                                if (!string.IsNullOrEmpty(val))
                                {
                                    val = Environment.ExpandEnvironmentVariables(val.Trim().Trim('"'));
                                    if (!val.StartsWith(@"\\", StringComparison.Ordinal) && File.Exists(val))
                                        return val;
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            if (stem.Length >= 3)
            {
                for (int r = 0; r < roots.Length; r++)
                {
                    try
                    {
                        using (RegistryKey baseKey = roots[r].OpenSubKey(SubPath, false))
                        {
                            if (baseKey == null) continue;
                            string[] names = baseKey.GetSubKeyNames();
                            for (int i = 0; i < names.Length; i++)
                            {
                                string subStem = Path.GetFileNameWithoutExtension(names[i]) ?? "";
                                if (string.Equals(subStem, stem, StringComparison.OrdinalIgnoreCase) ||
                                    (stem.Length >= 4 && subStem.IndexOf(stem, StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    using (RegistryKey sk = baseKey.OpenSubKey(names[i], false))
                                    {
                                        if (sk == null) continue;
                                        string val = Convert.ToString(sk.GetValue(null), CultureInfo.InvariantCulture);
                                        if (!string.IsNullOrEmpty(val))
                                        {
                                            val = Environment.ExpandEnvironmentVariables(val.Trim().Trim('"'));
                                            if (!val.StartsWith(@"\\", StringComparison.Ordinal) && File.Exists(val))
                                                return val;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            return null;
        }

        private static void CollectStartMenuShortcuts(string dir, List<string> outFiles, int depth)
        {
            if (depth > 6 || string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) return;
                string[] lnks = Directory.GetFiles(dir, "*.lnk");
                for (int i = 0; i < lnks.Length; i++) outFiles.Add(lnks[i]);
            }
            catch { }

            try
            {
                string[] subDirs = Directory.GetDirectories(dir);
                for (int i = 0; i < subDirs.Length; i++)
                    CollectStartMenuShortcuts(subDirs[i], outFiles, depth + 1);
            }
            catch { }
        }

        private static string LookupStartMenuShortcut(string query)
        {
            if (string.IsNullOrEmpty(query)) return null;
            if (query.IndexOf('\\') >= 0 || query.IndexOf('/') >= 0 || query.IndexOf(':') >= 0)
                return null;

            var shortcuts = new List<string>(256);
            try { CollectStartMenuShortcuts(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), shortcuts, 0); } catch { }
            try { CollectStartMenuShortcuts(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), shortcuts, 0); } catch { }

            string bestPath = null;
            int bestScore = 0;

            for (int i = 0; i < shortcuts.Count; i++)
            {
                string full = shortcuts[i];
                string name = Path.GetFileNameWithoutExtension(full) ?? "";
                if (string.IsNullOrEmpty(name)) continue;
                if (name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                int score = 0;
                if (string.Equals(name, query, StringComparison.OrdinalIgnoreCase))
                    score = 100;
                else if (name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    score = 88;
                else if (query.Length >= 3 && ContainsWordIgnoreCase(name, query))
                    score = 80;
                else if (query.Length >= 4 && name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    score = 65;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPath = full;
                    if (bestScore == 100) break;
                }
            }

            return bestPath;
        }

        internal static string ResolveAppTarget(string rawQuery)
        {
            if (string.IsNullOrEmpty(rawQuery)) return null;
            string q = rawQuery.Trim().Trim('"');
            if (string.IsNullOrEmpty(q)) return null;

            if (IsRefusedOpenPath(q))
                return null;

            string dirTarget = ResolveExistingDirectoryOnly(q);
            if (!string.IsNullOrEmpty(dirTarget))
                return dirTarget;

            string aliasTarget;
            if (KnownAppAliases.TryGetValue(q, out aliasTarget))
            {
                if (aliasTarget.EndsWith(":", StringComparison.Ordinal))
                    return aliasTarget;

                if (string.Equals(aliasTarget, "code", StringComparison.OrdinalIgnoreCase))
                {
                    string codeExe = FindExecutableInPath("Code.exe");
                    if (!string.IsNullOrEmpty(codeExe)) return codeExe;
                }

                string foundAlias = FindExecutableInPath(aliasTarget) ?? LookupRegistryAppPaths(aliasTarget);
                if (!string.IsNullOrEmpty(foundAlias))
                    return foundAlias;
            }

            string regPath = LookupRegistryAppPaths(q);
            if (!string.IsNullOrEmpty(regPath) &&
                regPath.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return regPath;
            }

            string lnkPath = LookupStartMenuShortcut(q);
            if (!string.IsNullOrEmpty(lnkPath))
                return lnkPath;

            SpacediveOsBridge.AppsFolderEntry appEntry = SpacediveOsBridge.LookupBestAppsFolderEntry(q);
            if (appEntry != null && !string.IsNullOrEmpty(appEntry.Aumid))
                return @"shell:AppsFolder\" + appEntry.Aumid;

            if (!string.IsNullOrEmpty(regPath))
                return regPath;

            return null;
        }

        internal static string ValidateExplicitUriScheme(string text)
        {
            return SpacediveOsBridge.ValidateUriForUiaServer(text);
        }

        private static JsonObj HandleOpen(string id, Dictionary<string, object> req)
        {
            string text = GetString(req, "text", "");
            if (string.IsNullOrEmpty(text)) text = GetString(req, "target", "");
            if (string.IsNullOrEmpty(text)) text = GetString(req, "name", "");
            string mode = GetString(req, "mode", "").Trim().ToLowerInvariant();
            text = (text ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(text))
            {
                return MakeError(id, "open_not_found");
            }

            // 0. Hard-refuse UNC paths (\\server\share) and arbitrary file/script/executable paths
            if (IsRefusedOpenPath(text))
            {
                return MakeError(id, "open_path_refused");
            }

            // 1. Validated hardened URI allowlist (spotify:, vscode:, ms-settings:, tradingview:, http/https, mailto, etc.)
            string uriStatus = ValidateExplicitUriScheme(text);
            if (uriStatus != null)
            {
                if (uriStatus != "VALID_URI")
                    return MakeError(id, uriStatus);
                string uriErr;
                IntPtr focusedHwnd;
                if (!SpacediveOsBridge.DispatchAllowedUri(text, mode, out uriErr, out focusedHwnd))
                    return MakeError(id, uriErr ?? "open_invalid_url");
                return MakeOk(id).Add("switched", focusedHwnd != IntPtr.Zero).Add("resolved", text);
            }

            // 2. Existing local directories & folder aliases ONLY (never raw files!)
            string existingDir = ResolveExistingDirectoryOnly(text);
            if (!string.IsNullOrEmpty(existingDir))
            {
                try
                {
                    if (Directory.Exists(existingDir))
                    {
                        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                        string explorerExe = Path.Combine(winDir, "explorer.exe");
                        if (!File.Exists(explorerExe)) explorerExe = "explorer.exe";
                        var psiDir = new ProcessStartInfo(explorerExe, "\"" + existingDir + "\"");
                        psiDir.UseShellExecute = false;
                        using (Process p = Process.Start(psiDir)) { }
                        return MakeOk(id).Add("switched", false).Add("resolved", existingDir);
                    }
                }
                catch
                {
                    return MakeError(id, "open_not_found");
                }
            }

            // 3. Search existing visible top-level windows (excluding Spacedive)
            string matchedTitle;
            IntPtr existingHwnd = FindExistingMatchingWindow(text, out matchedTitle);
            if (existingHwnd != IntPtr.Zero)
            {
                if (mode != "background")
                    ForceForegroundWindow(existingHwnd);
                return MakeOk(id).Add("switched", true).Add("resolved", matchedTitle);
            }

            // 4. Resolve allowlisted app aliases, Registry App Paths, Start Menu .lnk, or shell:AppsFolder\<AUMID>
            string resolved = ResolveAppTarget(text);
            if (string.IsNullOrEmpty(resolved))
            {
                return MakeError(id, "open_not_found");
            }

            if (resolved.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
            {
                string aumid = resolved.Substring(@"shell:AppsFolder\".Length);
                SpacediveOsBridge.AppsFolderEntry entry = SpacediveOsBridge.LookupBestAppsFolderEntry(aumid) ??
                                                          SpacediveOsBridge.LookupBestAppsFolderEntry(text);
                uint actPid;
                string actErr;
                bool isPkg = (entry != null) ? entry.IsPackaged : (aumid.IndexOf('!') > 0);
                string disp = (entry != null) ? entry.Name : text;
                if (!SpacediveOsBridge.ActivateAppsFolderAumid(aumid, isPkg, disp, mode, out actPid, out actErr))
                    return MakeError(id, "open_not_found");
                return MakeOk(id).Add("switched", false).Add("resolved", resolved).Add("pid", (int)actPid);
            }

            try
            {
                var psi = new ProcessStartInfo(resolved);
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi)) { }
                return MakeOk(id).Add("switched", false).Add("resolved", resolved);
            }
            catch
            {
                return MakeError(id, "open_not_found");
            }
        }

        // ------------------------------------------------------------------
        // 7. op="clipboard_png" (Runs on [STAThread] main thread)
        // ------------------------------------------------------------------
        private static System.Drawing.Bitmap DecodeBase64PngToBitmap(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return null;
            string clean = b64.Trim();
            int comma = clean.IndexOf(',');
            if (comma >= 0 && clean.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
            {
                clean = clean.Substring(comma + 1);
            }
            byte[] raw = Convert.FromBase64String(clean);
            using (var ms = new MemoryStream(raw))
            using (System.Drawing.Image img = System.Drawing.Image.FromStream(ms))
            {
                return new System.Drawing.Bitmap(img);
            }
        }

        private static JsonObj HandleClipboardPngOnSta(string id, Dictionary<string, object> req)
        {
            string b64 = GetString(req, "png_b64", "");
            if (string.IsNullOrEmpty(b64))
                return MakeError(id, "missing_png_b64");

            try
            {
                using (System.Drawing.Bitmap bmp = DecodeBase64PngToBitmap(b64))
                {
                    if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0)
                        return MakeError(id, "invalid_png");

                    Exception lastErr = null;
                    for (int attempt = 0; attempt < 5; attempt++)
                    {
                        try
                        {
                            System.Windows.Forms.Clipboard.SetImage(bmp);
                            lastErr = null;
                            break;
                        }
                        catch (Exception ex)
                        {
                            lastErr = ex;
                            Thread.Sleep(20);
                        }
                    }

                    if (lastErr != null)
                        return MakeError(id, "clipboard_busy: " + lastErr.Message);

                    return MakeOk(id).Add("width", bmp.Width).Add("height", bmp.Height);
                }
            }
            catch (Exception ex)
            {
                return MakeError(id, "invalid_png: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // Selftest (--selftest)
        // ------------------------------------------------------------------
        private static bool GetJsonBoolField(JsonObj obj, string key)
        {
            if (obj == null) return false;
            for (int i = 0; i < obj.Fields.Count; i++)
            {
                if (obj.Fields[i].Key == key && obj.Fields[i].Value is bool)
                    return (bool)obj.Fields[i].Value;
            }
            return false;
        }

        private static bool HasJsonField(JsonObj obj, string key)
        {
            if (obj == null) return false;
            for (int i = 0; i < obj.Fields.Count; i++)
            {
                if (obj.Fields[i].Key == key)
                    return true;
            }
            return false;
        }

        private static int RunSelfTest()
        {
            EnsureWinEventHookStarted();

            bool uiaOk = false;
            bool clipboardOk = false;
            bool resolverOk = false;
            bool v03SecurityOk = false;

            try
            {
                var uncReq = new Dictionary<string, object>();
                uncReq["text"] = @"\\attacker\share\x";
                JsonObj uncRes = HandleOpen("t_unc", uncReq);

                var cmdReq = new Dictionary<string, object>();
                cmdReq["text"] = @"C:\Windows\System32\cmd.exe";
                JsonObj cmdRes = HandleOpen("t_cmd", cmdReq);

                var batReq = new Dictionary<string, object>();
                batReq["text"] = "evil.bat";
                JsonObj batRes = HandleOpen("t_bat", batReq);

                // CRITICAL: Evaluate WPF System.Windows.Automation.ControlType on MTA worker (NEVER on [STAThread] Main!)
                // Initializing WPF UIAutomation on [STAThread] creates an STA UIA HWND that deadlocks cross-thread UIAutomationCore calls while Main blocks in WaitOne!
                JsonObj ctrlCheck = RunOnMtaWorker("selftest_roles", delegate()
                {
                    bool rolesOk =
                        MapControlRole(ControlType.Edit) == "field" &&
                        MapControlRole(ControlType.Document) == "document" &&
                        IsActionableControl(ControlType.Document) &&
                        IsActionableControl(ControlType.Slider) &&
                        IsActionableControl(ControlType.Spinner);
                    return new JsonObj().Add("ok", rolesOk);
                }, 2000);

                v03SecurityOk =
                    GetJsonBoolField(ctrlCheck, "ok") &&
                    ValidateExplicitUriScheme("https://spacedive.dev/docs") == "VALID_URI" &&
                    ValidateExplicitUriScheme("mailto:test@example.com") == "VALID_URI" &&
                    ValidateExplicitUriScheme("ms-settings:") == "VALID_URI" &&
                    ValidateExplicitUriScheme("javascript:alert(1)") == "open_scheme_refused" &&
                    ValidateExplicitUriScheme("file:///C:/Windows/System32/cmd.exe") == "open_scheme_refused" &&
                    !GetJsonBoolField(uncRes, "ok") &&
                    !GetJsonBoolField(cmdRes, "ok") &&
                    !GetJsonBoolField(batRes, "ok") &&
                    ResolveAppTarget(@"\\attacker\share\x") == null &&
                    ResolveAppTarget(@"C:\Windows\System32\cmd.exe") == null;
            }
            catch { }

            try
            {
                JsonObj uiaCheck = RunOnMtaWorker("selftest", delegate()
                {
                    NativeUiaCom.IUIAutomation nativeUia = GetNativeUia();
                    bool rootValid = (nativeUia != null) || (AutomationElement.RootElement != null);
                    JsonObj st = HandleState("st", null);
                    JsonObj stCached = HandleState("st2", null);

                    var axReq = new Dictionary<string, object>();
                    axReq["hwnd"] = -1L;

                    JsonObj ax = HandleAxQuery("ax", axReq);
                    var selReq = new Dictionary<string, object>();
                    selReq["x"] = 8.0;
                    selReq["y"] = 8.0;
                    JsonObj sel = HandleSelectedText("sel", selReq);
                    List<object> chain = QueryElementChainAt(64.0, 64.0, 2);
                    bool stateFieldsOk =
                        GetJsonBoolField(st, "ok") &&
                        HasJsonField(st, "high_il") &&
                        HasJsonField(st, "fg_hwnd") &&
                        HasJsonField(st, "ui_gen") &&
                        HasJsonField(st, "secure_rects") &&
                        GetJsonBoolField(stCached, "ok") &&
                        GetJsonBoolField(ax, "ok") &&
                        HasJsonField(ax, "secure_rects") &&
                        GetJsonBoolField(sel, "ok");
                    bool ok = rootValid && stateFieldsOk && chain != null;
                    return new JsonObj().Add("ok", ok);
                }, 5500);
                uiaOk = GetJsonBoolField(uiaCheck, "ok");
            }
            catch { }

            try
            {
                using (System.Drawing.Bitmap bmp = DecodeBase64PngToBitmap(SelfTestPngB64))
                {
                    clipboardOk = (bmp != null && bmp.Width == 2 && bmp.Height == 2);
                }
            }
            catch { }

            try
            {
                string notepadTarget = ResolveAppTarget("Notepad");
                string calcTarget = ResolveAppTarget("Calculator");
                string downloadsTarget = ResolveAppTarget("Downloads");
                resolverOk =
                    !string.IsNullOrEmpty(notepadTarget) &&
                    !string.IsNullOrEmpty(calcTarget) &&
                    !string.IsNullOrEmpty(downloadsTarget);
            }
            catch { }

            bool osBridgeOk = false;
            try
            {
                JsonObj osCheck = RunOnMtaWorker("selftest_os", delegate()
                {
                    return new JsonObj().Add("ok", SpacediveOsBridge.RunSelfTest());
                }, 4000);
                osBridgeOk = GetJsonBoolField(osCheck, "ok");
            }
            catch { }

            bool menuInspectOk = false;
            try
            {
                JsonObj menuCheck = RunOnMtaWorker("selftest_menu", delegate()
                {
                    bool humanizeOk =
                        HumanizeAutomationId("PencilButton") == "Pencil" &&
                        HumanizeAutomationId("FillWithColorButton") == "Fill with color" &&
                        HumanizeAutomationId("RectangleTool") == "Rectangle" &&
                        HumanizeAutomationId("BrushesSplitButton") == "Brushes" &&
                        HumanizeAutomationId("1042") == "" &&
                        CleanHumanText("\uED63 Pencil") == "Pencil" &&
                        CleanHumanText("\uE70F") == "";

                    // Exercise live COM pattern probe helper (SelectionItem / Toggle / ExpandCollapse / LegacyIAccessible)
                    NativeUiaCom.IUIAutomation uia = GetNativeUia();
                    bool livePatHygieneOk = (uia != null);
                    if (uia != null)
                    {
                        NativeUiaCom.IUIAutomationElement rootEl = null;
                        try
                        {
                            IntPtr fg = GetRealForegroundWindow();
                            if (fg != IntPtr.Zero && !IsHungAppWindow(fg))
                            {
                                rootEl = uia.ElementFromHandle(fg);
                                if (rootEl != null)
                                {
                                    bool isSel, isExp;
                                    string lDesc, lHelp, lKey;
                                    TryProbeLiveToolbarPatterns(rootEl, out isSel, out isExp, out lDesc, out lHelp, out lKey);
                                }
                            }
                        }
                        catch { }
                        finally
                        {
                            NativeUiaCom.SafeRelease(rootEl);
                        }
                    }

                    // Warmup 1 pass then check JSON round-trip + COM handle release hygiene across repeated runs
                    var tbInvalidReq = new Dictionary<string, object>();
                    tbInvalidReq["hwnd"] = -1L;
                    tbInvalidReq["region"] = "top";
                    tbInvalidReq["max_items"] = 24;
                    JsonObj tbEmpty = HandleInspectToolbar("tb_empty", tbInvalidReq);

                    var tbLiveReq = new Dictionary<string, object>();
                    tbLiveReq["region"] = "auto";
                    tbLiveReq["max_items"] = 32;
                    JsonObj tbLive = HandleInspectToolbar("tb_live", tbLiveReq);

                    var ttReq = new Dictionary<string, object>();
                    ttReq["x"] = 400;
                    ttReq["y"] = 100;
                    ttReq["radius_px"] = 320;
                    JsonObj ttLive = HandleReadTooltips("tt_live", ttReq);

                    string tbJson = MiniJson.Serialize(tbLive);
                    Dictionary<string, object> tbParsed = MiniJson.ParseObject(tbJson);
                    string ttJson = MiniJson.Serialize(ttLive);
                    Dictionary<string, object> ttParsed = MiniJson.ParseObject(ttJson);

                    bool jsonOk =
                        GetJsonBoolField(tbEmpty, "ok") &&
                        GetJsonBoolField(tbLive, "ok") &&
                        HasJsonField(tbLive, "items") &&
                        HasJsonField(tbLive, "open_popups") &&
                        HasJsonField(tbLive, "crop_rect_phys") &&
                        HasJsonField(tbLive, "secure_rects") &&
                        GetJsonBoolField(ttLive, "ok") &&
                        HasJsonField(ttLive, "tooltips") &&
                        HasJsonField(ttLive, "open_popups") &&
                        tbParsed != null && tbParsed.ContainsKey("items") && tbParsed.ContainsKey("open_popups") &&
                        ttParsed != null && ttParsed.ContainsKey("tooltips") && ttParsed.ContainsKey("open_popups");

                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    int handlesBefore;
                    using (Process self = Process.GetCurrentProcess())
                    {
                        handlesBefore = self.HandleCount;
                    }

                    for (int iter = 0; iter < 4; iter++)
                    {
                        JsonObj r1 = HandleInspectToolbar("tb_loop", tbInvalidReq);
                        JsonObj r2 = HandleReadTooltips("tt_loop", ttReq);
                        if (!GetJsonBoolField(r1, "ok") || !GetJsonBoolField(r2, "ok"))
                            jsonOk = false;
                    }

                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    int handlesAfter;
                    using (Process self = Process.GetCurrentProcess())
                    {
                        handlesAfter = self.HandleCount;
                    }
                    bool noHandleLeak = (handlesAfter - handlesBefore) <= 24;

                    return new JsonObj().Add("ok", humanizeOk && livePatHygieneOk && jsonOk && noHandleLeak);
                }, 5500);
                menuInspectOk = GetJsonBoolField(menuCheck, "ok");
            }
            catch { }

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "SELFTEST UIA={0} CLIPBOARD={1} RESOLVER={2} V03_SECURITY={3} OS_BRIDGE={4} MENU_INSPECT={5}",
                uiaOk,
                clipboardOk,
                resolverOk,
                v03SecurityOk,
                osBridgeOk,
                menuInspectOk));

            return (uiaOk && clipboardOk && resolverOk && v03SecurityOk && osBridgeOk && menuInspectOk) ? 0 : 1;
        }

        private static JsonObj DispatchMtaOp(string id, string op, Dictionary<string, object> req)
        {
            switch (op)
            {
                case "state":
                    return HandleState(id, req);
                case "element_at":
                    return HandleElementAt(id, req);
                case "ax_query":
                    return HandleAxQuery(id, req);
                case "inspect_toolbar":
                    return HandleInspectToolbar(id, req);
                case "read_tooltips":
                    return HandleReadTooltips(id, req);
                case "ax_act":
                    return HandleAxAct(id, req);
                case "bg_click":
                    return HandleBgClick(id, req);
                case "bg_type":
                    return HandleBgType(id, req);
                case "bg_scroll":
                    return HandleBgScroll(id, req);
                case "selected_text":
                    return HandleSelectedText(id, req);
                case "find_window":
                    return HandleFindWindow(id, req);
                case "open":
                    return HandleOpen(id, req);
                case "os":
                    return SpacediveOsBridge.HandleOs(id, req);
                case "office":
                    if (req == null) req = new Dictionary<string, object>();
                    req["domain"] = "office";
                    return SpacediveOsBridge.HandleOs(id, req);
                case "ping":
                    return MakeOk(id).Add("pong", true).Add("ui_gen", Interlocked.Read(ref UiGeneration));
                default:
                    return MakeError(id, "unknown_op");
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            InitDpiAwareness();
            var utf8NoBom = new UTF8Encoding(false);
            Console.InputEncoding = utf8NoBom;
            Console.OutputEncoding = utf8NoBom;

            if (args != null && args.Length > 0 && args[0] == "--selftest")
            {
                return RunSelfTest();
            }

            EnsureWinEventHookStarted();
            SpacediveOsBridge.StartBackgroundWarmup();

            lock (WorkerLock)
            {
                EnsureMtaWorkerLocked();
            }

            string line;
            while ((line = Console.In.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;

                Dictionary<string, object> req = null;
                try
                {
                    req = MiniJson.ParseObject(trimmed);
                }
                catch
                {
                    req = null;
                }

                if (req == null)
                {
                    Console.Out.WriteLine(MiniJson.Serialize(MakeError("", "invalid_json")));
                    Console.Out.Flush();
                    continue;
                }

                string id = GetString(req, "id", "");
                string op = GetString(req, "op", "");

                if (op == "quit")
                {
                    Console.Out.WriteLine(MiniJson.Serialize(MakeOk(id)));
                    Console.Out.Flush();
                    break;
                }

                JsonObj resp;
                if (op == "clipboard_png")
                {
                    resp = HandleClipboardPngOnSta(id, req);
                }
                else
                {
                    int timeoutMs = GetOpTimeoutMs(op);
                    resp = RunOnMtaWorker(id, delegate() { return DispatchMtaOp(id, op, req); }, timeoutMs);
                }

                Console.Out.WriteLine(MiniJson.Serialize(resp));
                Console.Out.Flush();
            }

            return 0;
        }
    }
}
