// 컴파일 전용 스텁. 실제 게임의 UnityEngine.dll과 같은 이름·시그니처만 흉내 낸다. 배포하지 않는다.
using System;
[assembly: System.Reflection.AssemblyVersion("0.0.0.0")]
namespace UnityEngine
{
    public class Object { public static void DontDestroyOnLoad(Object target) { } public static void Destroy(Object obj) { } }
    public class Component : Object { }
    public class Behaviour : Component { }
    public class MonoBehaviour : Behaviour { }
    public sealed class GameObject : Object { public GameObject(string name) { } public T AddComponent<T>() where T : Component { return null; } }
    public sealed class Application { public static bool isFocused { get { return true; } } }
    public sealed class Screen { public static int width { get { return 0; } } public static int height { get { return 0; } } }
    public struct Rect { public Rect(float x, float y, float width, float height) { } public float x { get { return 0; } set { } } public float y { get { return 0; } set { } } }
    public struct Color { public float r, g, b, a; public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; } public static Color white { get { return new Color(1, 1, 1, 1); } } }
    public sealed class GUILayoutOption { }
    public class GUI
    {
        public static Color color { get { return default(Color); } set { } }
        public static Color backgroundColor { get { return default(Color); } set { } }
        public static void Box(Rect position, string text) { }
        public static void Label(Rect position, string text) { }
    }
    public class GUILayout
    {
        public static void Label(string text, params GUILayoutOption[] options) { }
        public static bool Toggle(bool value, string text, params GUILayoutOption[] options) { return value; }
        public static string TextField(string text, params GUILayoutOption[] options) { return text; }
        public static void BeginHorizontal(params GUILayoutOption[] options) { }
        public static void EndHorizontal() { }
        public static void Space(float pixels) { }
        public static int Toolbar(int selected, string[] texts, params GUILayoutOption[] options) { return selected; }
        public static float HorizontalSlider(float value, float leftValue, float rightValue, params GUILayoutOption[] options) { return value; }
        public static bool Button(string text, params GUILayoutOption[] options) { return false; }
        public static GUILayoutOption Width(float width) { return null; }
        public static GUILayoutOption Height(float width) { return null; }
    }
}
