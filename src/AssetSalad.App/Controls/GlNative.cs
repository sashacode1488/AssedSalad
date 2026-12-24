using System.Runtime.InteropServices;

namespace AssetSalad.App.Controls;

/// <summary>
/// Minimal zero-dependency Win32 WGL + OpenGL bindings (opengl32.dll / gdi32.dll / user32.dll)
/// for hardware-accelerated 3D mesh previews without external NuGet packages.
/// </summary>
internal static class GlNative
{
    public const uint PFD_DRAW_TO_WINDOW = 0x00000004;
    public const uint PFD_SUPPORT_OPENGL = 0x00000020;
    public const uint PFD_DOUBLEBUFFER = 0x00000001;
    public const byte PFD_TYPE_RGBA = 0;
    public const byte PFD_MAIN_PLANE = 0;

    public const uint GL_COLOR_BUFFER_BIT = 0x00004000;
    public const uint GL_DEPTH_BUFFER_BIT = 0x00000100;

    public const uint GL_DEPTH_TEST = 0x0B71;
    public const uint GL_TEXTURE_2D = 0x0DE1;
    public const uint GL_LIGHTING = 0x0B50;
    public const uint GL_LIGHT0 = 0x4000;
    public const uint GL_LIGHT1 = 0x4001;
    public const uint GL_COLOR_MATERIAL = 0x0B57;
    public const uint GL_NORMALIZE = 0x0BA1;
    public const uint GL_BLEND = 0x0BE2;
    public const uint GL_ALPHA_TEST = 0x0BC0;
    public const uint GL_GREATER = 0x0204;
    public const uint GL_SRC_ALPHA = 0x0302;
    public const uint GL_ONE_MINUS_SRC_ALPHA = 0x0303;
    public const uint GL_LIGHT_MODEL_TWO_SIDE = 0x0B52;
    public const uint GL_POLYGON_OFFSET_LINE = 0x2A02;
    public const uint GL_CULL_FACE = 0x0B44;

    public const uint GL_LINES = 0x0001;
    public const uint GL_LINE_LOOP = 0x0002;
    public const uint GL_LINE_STRIP = 0x0003;
    public const uint GL_TRIANGLES = 0x0004;
    public const uint GL_TRIANGLE_FAN = 0x0006;
    public const uint GL_QUADS = 0x0007;
    public const uint GL_FRONT_AND_BACK = 0x0408;
    public const uint GL_FILL = 0x1B02;
    public const uint GL_LINE = 0x1B01;

    public const uint GL_UNPACK_ALIGNMENT = 0x0CF5;
    public const uint GL_PACK_ALIGNMENT = 0x0D05;

    public const uint GL_PROJECTION = 0x1701;
    public const uint GL_MODELVIEW = 0x1700;
    public const uint GL_TEXTURE = 0x1702;

    public const uint GL_TEXTURE_MIN_FILTER = 0x2801;
    public const uint GL_TEXTURE_MAG_FILTER = 0x2800;
    public const uint GL_TEXTURE_WRAP_S = 0x2802;
    public const uint GL_TEXTURE_WRAP_T = 0x2803;
    public const int GL_LINEAR = 0x2601;
    public const int GL_REPEAT = 0x2901;

    public const uint GL_RGBA = 0x1908;
    public const uint GL_BGRA_EXT = 0x80E1;
    public const uint GL_UNSIGNED_BYTE = 0x1401;

    public const uint GL_AMBIENT_AND_DIFFUSE = 0x1602;
    public const uint GL_AMBIENT = 0x1200;
    public const uint GL_DIFFUSE = 0x1201;
    public const uint GL_POSITION = 0x1203;
    public const uint GL_COMPILE = 0x1300;
    public const uint GL_MODULATE = 0x2100;
    public const uint GL_TEXTURE_ENV = 0x2300;
    public const uint GL_TEXTURE_ENV_MODE = 0x2200;

    [StructLayout(LayoutKind.Sequential)]
    public struct PIXELFORMATDESCRIPTOR
    {
        public ushort nSize;
        public ushort nVersion;
        public uint dwFlags;
        public byte iPixelType;
        public byte cColorBits;
        public byte cRedBits;
        public byte cRedShift;
        public byte cGreenBits;
        public byte cGreenShift;
        public byte cBlueBits;
        public byte cBlueShift;
        public byte cAlphaBits;
        public byte cAlphaShift;
        public byte cAccumBits;
        public byte cAccumRedBits;
        public byte cAccumGreenBits;
        public byte cAccumBlueBits;
        public byte cAccumAlphaBits;
        public byte cDepthBits;
        public byte cStencilBits;
        public byte cAuxBuffers;
        public byte iLayerType;
        public byte bReserved;
        public uint dwLayerMask;
        public uint dwVisibleMask;
        public uint dwDamageMask;
    }

    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")] public static extern int ChoosePixelFormat(IntPtr hdc, ref PIXELFORMATDESCRIPTOR ppfd);
    [DllImport("gdi32.dll")] public static extern bool SetPixelFormat(IntPtr hdc, int iPixelFormat, ref PIXELFORMATDESCRIPTOR ppfd);
    [DllImport("gdi32.dll")] public static extern bool SwapBuffers(IntPtr hdc);

    [DllImport("opengl32.dll")] public static extern IntPtr wglCreateContext(IntPtr hdc);
    [DllImport("opengl32.dll")] public static extern bool wglDeleteContext(IntPtr hglrc);
    [DllImport("opengl32.dll")] public static extern bool wglMakeCurrent(IntPtr hdc, IntPtr hglrc);

    [DllImport("opengl32.dll")] public static extern void glViewport(int x, int y, int width, int height);
    [DllImport("opengl32.dll")] public static extern void glClearColor(float r, float g, float b, float a);
    [DllImport("opengl32.dll")] public static extern void glClear(uint mask);
    [DllImport("opengl32.dll")] public static extern void glEnable(uint cap);
    [DllImport("opengl32.dll")] public static extern void glDisable(uint cap);
    [DllImport("opengl32.dll")] public static extern void glMatrixMode(uint mode);
    [DllImport("opengl32.dll")] public static extern void glLoadIdentity();
    [DllImport("opengl32.dll")] public static extern void glLoadMatrixf(float[] m);
    [DllImport("opengl32.dll")] public static extern void glMultMatrixf(float[] m);
    [DllImport("opengl32.dll")] public static extern void glTranslatef(float x, float y, float z);
    [DllImport("opengl32.dll")] public static extern void glRotatef(float angle, float x, float y, float z);
    [DllImport("opengl32.dll")] public static extern void glScalef(float x, float y, float z);
    [DllImport("opengl32.dll")] public static extern void glPolygonMode(uint face, uint mode);
    [DllImport("opengl32.dll")] public static extern void glPolygonOffset(float factor, float units);
    [DllImport("opengl32.dll")] public static extern void glLineWidth(float width);
    [DllImport("opengl32.dll")] public static extern void glAlphaFunc(uint func, float refVal);
    [DllImport("opengl32.dll")] public static extern void glBlendFunc(uint sfactor, uint dfactor);
    [DllImport("opengl32.dll")] public static extern void glColorMaterial(uint face, uint mode);
    [DllImport("opengl32.dll")] public static extern void glLightfv(uint light, uint pname, float[] param);
    [DllImport("opengl32.dll")] public static extern void glLightModeli(uint pname, int param);
    [DllImport("opengl32.dll")] public static extern void glTexEnvi(uint target, uint pname, int param);

    [DllImport("opengl32.dll")] public static extern void glGenTextures(int n, uint[] textures);
    [DllImport("opengl32.dll")] public static extern void glDeleteTextures(int n, uint[] textures);
    [DllImport("opengl32.dll")] public static extern void glBindTexture(uint target, uint texture);
    [DllImport("opengl32.dll")] public static extern void glTexParameteri(uint target, uint pname, int param);
    [DllImport("opengl32.dll")] public static extern void glTexImage2D(uint target, int level, int internalformat, int width, int height, int border, uint format, uint type, IntPtr pixels);
    [DllImport("opengl32.dll")] public static extern void glPixelStorei(uint pname, int param);
    [DllImport("opengl32.dll")] public static extern void glReadPixels(int x, int y, int width, int height, uint format, uint type, IntPtr pixels);

    [DllImport("opengl32.dll")] public static extern uint glGenLists(int range);
    [DllImport("opengl32.dll")] public static extern void glDeleteLists(uint list, int range);
    [DllImport("opengl32.dll")] public static extern void glNewList(uint list, uint mode);
    [DllImport("opengl32.dll")] public static extern void glEndList();
    [DllImport("opengl32.dll")] public static extern void glCallList(uint list);

    [DllImport("opengl32.dll")] public static extern void glBegin(uint mode);
    [DllImport("opengl32.dll")] public static extern void glEnd();
    [DllImport("opengl32.dll")] public static extern void glVertex3f(float x, float y, float z);
    [DllImport("opengl32.dll")] public static extern void glNormal3f(float nx, float ny, float nz);
    [DllImport("opengl32.dll")] public static extern void glTexCoord2f(float u, float v);
    [DllImport("opengl32.dll")] public static extern void glColor4f(float r, float g, float b, float a);
}
