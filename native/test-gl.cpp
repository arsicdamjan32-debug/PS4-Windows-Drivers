// Exercise the optional x64 OpenGL pair in this executable's private directory.
// No INF installation, system DLL replacement, or PS4 hardware is required.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <GL/gl.h>
#include <cstdio>
#include <cstdlib>
#include <cstring>

#define CHECK(expr) do { if (!(expr)) { \
    std::fprintf(stderr, "OpenGL test failed at line %d: %s (win32 %lu)\n", __LINE__, #expr, GetLastError()); \
    return 1; } } while (0)

int main(int argc, char** argv)
{
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    const bool direct = argc == 2 && !std::strcmp(argv[1], "direct");
    const HMODULE gl = GetModuleHandleW(L"opengl32.dll");
    CHECK(gl && GetProcAddress(gl, "PS4SoftpipeFrontend"));
    CHECK(GetModuleHandleW(L"ps4gpu_gl.dll"));
    auto choose = direct ? reinterpret_cast<decltype(&ChoosePixelFormat)>(GetProcAddress(gl, "wglChoosePixelFormat"))
                         : &ChoosePixelFormat;
    auto set = direct ? reinterpret_cast<decltype(&SetPixelFormat)>(GetProcAddress(gl, "wglSetPixelFormat"))
                      : &SetPixelFormat;
    auto swap = direct ? reinterpret_cast<decltype(&SwapBuffers)>(GetProcAddress(gl, "wglSwapBuffers")) : &SwapBuffers;
    CHECK(choose && set && swap);
    WNDCLASSW cls = {};
    cls.style = CS_OWNDC;
    cls.lpfnWndProc = DefWindowProcW;
    cls.hInstance = GetModuleHandleW(nullptr);
    cls.lpszClassName = L"PS4SoftwareGLSmoke";
    CHECK(RegisterClassW(&cls));
    HWND window = CreateWindowW(cls.lpszClassName, L"GL test", WS_POPUP, 0, 0, 65, 63, nullptr, nullptr, cls.hInstance, nullptr);
    CHECK(window);
    HDC dc = GetDC(window);
    CHECK(dc);
    PIXELFORMATDESCRIPTOR pfd = {};
    pfd.nSize = sizeof(pfd);
    pfd.nVersion = 1;
    pfd.dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER;
    pfd.iPixelType = PFD_TYPE_RGBA;
    pfd.cColorBits = 32;
    pfd.cAlphaBits = 8;
    pfd.cDepthBits = 24;
    pfd.cStencilBits = 8;
    int format = choose(dc, &pfd);
    CHECK(format && set(dc, format, &pfd));
    HGLRC bootstrap = wglCreateContext(dc);
    CHECK(bootstrap && wglMakeCurrent(dc, bootstrap));
#define LOAD(var, type, symbol) auto var = reinterpret_cast<type>(wglGetProcAddress(symbol)); CHECK(var)
    LOAD(attribs, HGLRC (WINAPI *)(HDC, HGLRC, const int*), "wglCreateContextAttribsARB");
    const int version[] = {0x2091, 2, 0x2092, 0, 0}; // WGL_CONTEXT_MAJOR/MINOR_VERSION_ARB
    HGLRC ctx = attribs(dc, nullptr, version);
    CHECK(ctx && wglMakeCurrent(dc, ctx));
    CHECK(wglDeleteContext(bootstrap));
    const char* renderer = reinterpret_cast<const char*>(glGetString(GL_RENDERER));
    CHECK(renderer && std::strstr(renderer, "softpipe"));
    std::printf("%s %s via %s\n", renderer, glGetString(GL_VERSION), direct ? "WGL" : "GDI");
    LOAD(createShader, GLuint (WINAPI *)(GLenum), "glCreateShader");
    LOAD(source, void (WINAPI *)(GLuint, GLsizei, const char* const*, const GLint*), "glShaderSource");
    LOAD(compile, void (WINAPI *)(GLuint), "glCompileShader");
    LOAD(createProgram, GLuint (WINAPI *)(void), "glCreateProgram");
    LOAD(attach, void (WINAPI *)(GLuint, GLuint), "glAttachShader");
    LOAD(link, void (WINAPI *)(GLuint), "glLinkProgram");
    LOAD(use, void (WINAPI *)(GLuint), "glUseProgram");
    LOAD(interval, BOOL (WINAPI *)(int), "wglSwapIntervalEXT");
    LOAD(getInterval, int (WINAPI *)(void), "wglGetSwapIntervalEXT");
    char intervalText[16];
    const auto intervalLength = GetEnvironmentVariableA("WGL_SWAP_INTERVAL", intervalText, sizeof(intervalText));
    const bool overrideInterval = intervalLength == 1 && intervalText[0] == '0';
    CHECK(!interval(-1));
    CHECK(interval(9) && getInterval() == (overrideInterval ? 0 : 4));
    HWND second = CreateWindowW(cls.lpszClassName, L"Splash", WS_POPUP, 0, 0, 31, 31, nullptr, nullptr, cls.hInstance, nullptr);
    CHECK(second);
    HDC dc2 = GetDC(second);
    CHECK(dc2 && set(dc2, format, &pfd));
    CHECK(wglMakeCurrent(dc2, ctx));
    CHECK(getInterval() == (overrideInterval ? 0 : 1));
    CHECK(interval(2) && getInterval() == (overrideInterval ? 0 : 2));
    CHECK(wglMakeCurrent(dc, ctx) && getInterval() == (overrideInterval ? 0 : 4));
    CHECK(ReleaseDC(second, dc2));
    CHECK(DestroyWindow(second));
    std::puts("PASS independent per-window swap intervals");
    GLuint program = createProgram();
    GLuint vs = createShader(0x8b31), fs = createShader(0x8b30);
    const char* vertex = "#version 110\nvoid main() { gl_Position = gl_Vertex; }";
    const char* frag = "#version 110\nvoid main() { gl_FragColor = vec4(1,0,0,1); }";
    source(vs, 1, &vertex, nullptr);
    source(fs, 1, &frag, nullptr);
    compile(vs);
    compile(fs);
    attach(program, vs);
    attach(program, fs);
    link(program);
    use(program);
    CHECK(glGetError() == GL_NO_ERROR);
    ULONGLONG start = GetTickCount64();
    for (int i = 0; i < 12; ++i) {
        if (i == 0 || i == 6) CHECK(interval(i == 0 ? 1 : 0));
        CHECK(getInterval() == (overrideInterval || i >= 6 ? 0 : 1));
        glViewport(0, 0, 65, 63);
        glClearColor(0, 0, 1, 1);
        glClear(GL_COLOR_BUFFER_BIT);
        glBegin(GL_TRIANGLES);
        glVertex2f(-1, -1); glVertex2f(1, -1); glVertex2f(0, 1);
        glEnd();
        GLubyte pixel[4] = {};
        glReadPixels(32, 31, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, pixel);
        CHECK(glGetError() == GL_NO_ERROR && pixel[0] == 255 && pixel[1] == 0 && pixel[2] == 0);
        CHECK(swap(dc));
    }
    char limit[4];
    if (GetEnvironmentVariableA("PS4_GL_FPS", limit, sizeof(limit)) == 2 && !std::strcmp(limit, "40")) {
        CHECK(GetTickCount64() - start >= 245); // eleven 25 ms periods, allow timer granularity
        std::puts("PASS 40 FPS cap with swap interval zero");
    }
    CHECK(wglMakeCurrent(nullptr, nullptr));
    CHECK(wglDeleteContext(ctx));
    ReleaseDC(window, dc);
    CHECK(DestroyWindow(window));
    CHECK(UnregisterClassW(cls.lpszClassName, cls.hInstance));
    std::puts("PASS bootstrap and 2.0 contexts, GLSL draw, pixel readback, swap control and teardown");
    return 0;
}
