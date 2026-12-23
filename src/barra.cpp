// HKTDeskBarra.dll: se carga dentro de explorer.exe mediante la API de diagnostico XAML
// de Windows y cambia el fondo de la barra de tareas. No parchea codigo ni usa kernel.
//
// La app le habla con WM_COPYDATA a una ventana oculta de clase "HKTDeskBarraWnd1".
// Formato: modo|AARRGGBB|linea|radio|margen
//   modo: normal, transparente, color, vidrio (brillo y borde; el desenfoque lo pone la app detras)
#include <windows.h>
#include <ocidl.h>
#include <oleauto.h>
#include <xamlOM.h>
#include <windows.ui.xaml.media.h>
#include <windows.ui.xaml.shapes.h>
#include <windows.ui.xaml.markup.h>
#include <roapi.h>
#include <winstring.h>
#include <stdio.h>
#include <atomic>
#include <map>
#include <set>
#include <string>
#include <vector>

using ABI::Windows::UI::Xaml::Media::IBrush;
using ABI::Windows::UI::Xaml::Shapes::IShape;

// {6F0B7C52-3C1B-4B0E-9A57-2D1E5A6C9E41}
static const CLSID CLSID_HKTDesk =
    {0x6f0b7c52, 0x3c1b, 0x4b0e, {0x9a, 0x57, 0x2d, 0x1e, 0x5a, 0x6c, 0x9e, 0x41}};
#ifndef CLASE
#define CLASE L"HKTDeskBarraWnd1"
#endif
static const wchar_t* kClase = CLASE;
static HMODULE g_mod;

struct Bstr {
    BSTR s;
    Bstr(const std::wstring& v) : s(SysAllocStringLen(v.data(), (UINT)v.size())) {}
    ~Bstr() { SysFreeString(s); }
    Bstr(const Bstr&) = delete;
    Bstr& operator=(const Bstr&) = delete;
};

struct Config {
    std::wstring modo = L"normal";
    std::wstring color = L"00000000";
    bool linea = true;
    int radio = 0;
    int margen = 0;
};

class Tap : public IObjectWithSite, public IVisualTreeServiceCallback2 {
    std::atomic<long> refs{1};
    IUnknown* site = nullptr;
    IVisualTreeService3* svc = nullptr;
    HWND wnd = nullptr;
    Config cfg;
    std::set<InstanceHandle> fondos;                 // Taskbar.TaskbarBackground y su Grid
    std::map<InstanceHandle, bool> rects;            // rectangulo -> true si es la linea superior
    std::map<std::pair<InstanceHandle, std::wstring>, InstanceHandle> originales;

#ifdef REGISTRO
    template <class... A> static void Log(const wchar_t* f, A... a) {
        FILE* o = nullptr;
        if (!_wfopen_s(&o, REGISTRO, L"a, ccs=UTF-8") && o) { fwprintf(o, f, a...); fclose(o); }
    }
#else
    template <class... A> static void Log(const wchar_t*, A...) {}
#endif

    // GetPropertyIndex no reconoce estos nombres cortos en todas las versiones, asi que
    // se busca en la cadena de valores. El indice es el mismo para toda la clase: se recuerda.
    std::map<std::wstring, unsigned int> indices;
    bool Indice(InstanceHandle o, const wchar_t* prop, unsigned int* i) {
        auto it = indices.find(prop);
        if (it != indices.end()) { *i = it->second; return true; }
        bool ok = SUCCEEDED(svc->GetPropertyIndex(o, prop, i));
        if (!ok) {
            unsigned int nf = 0, nv = 0;
            PropertyChainSource* f = nullptr;
            PropertyChainValue* v = nullptr;
            HRESULT hr = svc->GetPropertyValuesChain(o, &nf, &f, &nv, &v);
            if (FAILED(hr)) { Log(L"cadena %s hr=%08X\n", prop, hr); return false; }
            for (unsigned int k = 0; k < nv; k++) {
                if (!ok && v[k].PropertyName && !wcscmp(v[k].PropertyName, prop)) {
                    *i = v[k].Index;
                    ok = true;
                    Log(L"[%u] %s : %s = %s\n", v[k].Index, prop, v[k].Type, v[k].Value ? v[k].Value : L"");
                }
                SysFreeString(v[k].Type); SysFreeString(v[k].DeclaringType); SysFreeString(v[k].ValueType);
                SysFreeString(v[k].ItemType); SysFreeString(v[k].Value); SysFreeString(v[k].PropertyName);
            }
            for (unsigned int k = 0; k < nf; k++) {
                SysFreeString(f[k].TargetType); SysFreeString(f[k].Name);
                SysFreeString(f[k].SrcInfo.FileName); SysFreeString(f[k].SrcInfo.Hash);
            }
            CoTaskMemFree(f);
            CoTaskMemFree(v);
        }
        if (ok) indices[prop] = *i;
        else Log(L"sin propiedad %s\n", prop);
        return ok;
    }

    // La API de diagnostico no acepta de vuelta el pincel original, asi que ese se lee
    // y se repone con la interfaz XAML del rectangulo. La referencia lo mantiene vivo.
    std::map<InstanceHandle, IBrush*> pinceles;
    IShape* Forma(InstanceHandle o) {
        IXamlDiagnostics* d = nullptr;
        IInspectable* obj = nullptr;
        IShape* f = nullptr;
        if (FAILED(site->QueryInterface(__uuidof(IXamlDiagnostics), (void**)&d))) return nullptr;
        if (SUCCEEDED(d->GetIInspectableFromHandle(o, &obj)) && obj) {
            obj->QueryInterface(__uuidof(IShape), (void**)&f);
            obj->Release();
        }
        d->Release();
        return f;
    }
    void GuardarPincel(InstanceHandle o) {
        Soltar(o);
        IBrush* b = nullptr;
        if (IShape* f = Forma(o)) {
            if (SUCCEEDED(f->get_Fill(&b)) && b) pinceles[o] = b;
            f->Release();
        }
    }
    void ReponerPincel(InstanceHandle o) {
        auto it = pinceles.find(o);
        if (it == pinceles.end()) return;
        if (IShape* f = Forma(o)) {
            f->put_Fill(it->second);
            f->Release();
        }
        Soltar(o);
    }
    void Soltar(InstanceHandle o) {
        auto it = pinceles.find(o);
        if (it != pinceles.end()) { it->second->Release(); pinceles.erase(it); }
    }

    struct Trazo { IBrush* pincel; double grosor; };
    std::map<InstanceHandle, Trazo> trazos;          // borde original, solo mientras hay vidrio

    static IBrush* Pincel(const wchar_t* xaml) {
        using namespace ABI::Windows::UI::Xaml::Markup;
        HSTRING_HEADER h1, h2;
        HSTRING clase, texto;
        IXamlReaderStatics* lector = nullptr;
        IInspectable* obj = nullptr;
        IBrush* b = nullptr;
        const wchar_t* n = RuntimeClass_Windows_UI_Xaml_Markup_XamlReader;
        if (FAILED(WindowsCreateStringReference(n, (UINT32)wcslen(n), &h1, &clase)) ||
            FAILED(WindowsCreateStringReference(xaml, (UINT32)wcslen(xaml), &h2, &texto)) ||
            FAILED(RoGetActivationFactory(clase, __uuidof(IXamlReaderStatics), (void**)&lector))) return nullptr;
        if (SUCCEEDED(lector->Load(texto, &obj)) && obj) {
            obj->QueryInterface(__uuidof(IBrush), (void**)&b);
            obj->Release();
        }
        lector->Release();
        return b;
    }

#define XAML_NS L"xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'"
    HRESULT PonerVidrio(InstanceHandle o) {
        IBrush* brillo = Pincel(L"<LinearGradientBrush " XAML_NS L" StartPoint='0,0' EndPoint='0,1'>"
            L"<GradientStop Color='#52FFFFFF' Offset='0'/><GradientStop Color='#16FFFFFF' Offset='0.4'/>"
            L"<GradientStop Color='#0AFFFFFF' Offset='0.75'/><GradientStop Color='#30FFFFFF' Offset='1'/></LinearGradientBrush>");
        IBrush* borde = Pincel(L"<LinearGradientBrush " XAML_NS L" StartPoint='0,0' EndPoint='1,1'>"
            L"<GradientStop Color='#D0FFFFFF' Offset='0'/><GradientStop Color='#48FFFFFF' Offset='0.4'/>"
            L"<GradientStop Color='#38FFFFFF' Offset='0.65'/><GradientStop Color='#A0FFFFFF' Offset='1'/></LinearGradientBrush>");
        IShape* f = Forma(o);
        HRESULT hr = E_FAIL;
        if (f && brillo && borde) {
            auto clave = std::make_pair(o, std::wstring(L"Fill"));
            if (!originales.count(clave)) { originales[clave] = 0; GuardarPincel(o); }
            if (!trazos.count(o)) {
                Trazo t = {};
                f->get_Stroke(&t.pincel);
                f->get_StrokeThickness(&t.grosor);
                trazos[o] = t;
            }
            hr = f->put_Fill(brillo);
            f->put_Stroke(borde);
            f->put_StrokeThickness(1);
        }
        if (f) f->Release();
        if (brillo) brillo->Release();
        if (borde) borde->Release();
        return hr;
    }
    void QuitarTrazo(InstanceHandle o, bool reponer) {
        auto it = trazos.find(o);
        if (it == trazos.end()) return;
        IShape* f = reponer ? Forma(o) : nullptr;
        if (f) {
            f->put_Stroke(it->second.pincel);
            f->put_StrokeThickness(it->second.grosor);
            f->Release();
        }
        if (it->second.pincel) it->second.pincel->Release();
        trazos.erase(it);
    }

    HRESULT Crear(const wchar_t* tipo, const std::wstring& valor, InstanceHandle* h) {
        Bstr t(tipo), v(valor);
        HRESULT hr = svc->CreateInstance(t.s, valor.empty() ? nullptr : v.s, h);
        Log(L"Crear %s '%s' hr=%08X\n", tipo, valor.c_str(), hr);
        return hr;
    }

    HRESULT Poner(InstanceHandle o, const wchar_t* prop, InstanceHandle valor, bool guardar = true) {
        unsigned int i;
        if (!Indice(o, prop, &i)) return E_FAIL;
        auto clave = std::make_pair(o, std::wstring(prop));
        if (guardar && !originales.count(clave)) {
            InstanceHandle prev = 0;
            svc->GetProperty(o, i, &prev);
            originales[clave] = prev;
            if (!wcscmp(prop, L"Fill")) GuardarPincel(o);
        }
        HRESULT hr = svc->SetProperty(o, valor, i);
        Log(L"Poner %s [%u] hr=%08X\n", prop, i, hr);
        return hr;
    }

    HRESULT Poner(InstanceHandle o, const wchar_t* prop, const wchar_t* tipo, const std::wstring& valor,
                  bool guardar = true) {
        InstanceHandle h = 0;
        HRESULT hr = Crear(tipo, valor, &h);
        return FAILED(hr) ? hr : Poner(o, prop, h, guardar);
    }

    void Restaurar(InstanceHandle o, const wchar_t* prop) {
        auto it = originales.find(std::make_pair(o, std::wstring(prop)));
        if (it == originales.end()) return;
        unsigned int i;
        if (Indice(o, prop, &i)) {
            // Limpiar Fill deja la barra vacia (el valor venia de la plantilla): se repone el pincel guardado.
            if (!wcscmp(prop, L"Fill")) ReponerPincel(o);
            else svc->ClearProperty(o, i);
        }
        originales.erase(it);
    }

    HRESULT Aplicar(InstanceHandle r, bool esLinea) {
        if (esLinea) {
            if (cfg.linea) { Restaurar(r, L"Opacity"); return S_OK; }
            return Poner(r, L"Opacity", L"Double", L"0");
        }
        HRESULT hr = S_OK;
        if (cfg.modo != L"vidrio") QuitarTrazo(r, true);
        if (cfg.modo == L"vidrio") {
            hr = PonerVidrio(r);
        } else if (cfg.modo == L"normal") {
            Restaurar(r, L"Fill");
        } else {
            std::wstring c = cfg.modo == L"transparente" ? L"#00000000" : L"#" + cfg.color;
            hr = Poner(r, L"Fill", L"Windows.UI.Xaml.Media.SolidColorBrush", c);
        }
        if (cfg.radio > 0) {
            Poner(r, L"RadiusX", L"Double", std::to_wstring(cfg.radio));
            Poner(r, L"RadiusY", L"Double", std::to_wstring(cfg.radio));
        } else {
            Restaurar(r, L"RadiusX");
            Restaurar(r, L"RadiusY");
        }
        if (cfg.margen > 0) {
            std::wstring m = std::to_wstring(cfg.margen);
            Poner(r, L"Margin", L"Windows.UI.Xaml.Thickness", m + L",2," + m + L",2");
        } else {
            Restaurar(r, L"Margin");
        }
        return hr;
    }

    // Devuelve la cantidad de fondos cambiados, o un HRESULT negativo si alguno fallo.
    LRESULT AplicarTodo() {
        LRESULT n = 0;
        HRESULT mal = S_OK;
        for (auto& r : rects) {
            HRESULT hr = Aplicar(r.first, r.second);
            if (FAILED(hr)) mal = hr;
            else if (!r.second) n++;
        }
        return FAILED(mal) ? (LRESULT)mal : n;
    }

    static bool Leer(const std::wstring& t, Config* c) {
        std::vector<std::wstring> p;
        size_t a = 0;
        for (;;) {
            size_t b = t.find(L'|', a);
            p.push_back(t.substr(a, b == std::wstring::npos ? b : b - a));
            if (b == std::wstring::npos) break;
            a = b + 1;
        }
        if (p.size() != 5 || p[1].size() != 8) return false;
        if (p[1].find_first_not_of(L"0123456789abcdefABCDEF") != std::wstring::npos) return false;
        c->modo = p[0];
        c->color = p[1];
        c->linea = p[2] == L"1";
        c->radio = min(24, max(0, _wtoi(p[3].c_str())));
        c->margen = min(600, max(0, _wtoi(p[4].c_str())));
        return true;
    }

    static LRESULT CALLBACK Proc(HWND h, UINT m, WPARAM w, LPARAM l) {
        Tap* yo = (Tap*)GetWindowLongPtrW(h, GWLP_USERDATA);
        if (m == WM_COPYDATA && yo) {
            auto cd = (COPYDATASTRUCT*)l;
            if (!cd || cd->dwData != 0x4C5A || !cd->lpData || cd->cbData > 512) return 0;
            std::wstring t((wchar_t*)cd->lpData, cd->cbData / sizeof(wchar_t));
            while (!t.empty() && t.back() == 0) t.pop_back();
            Config c;
            if (!Leer(t, &c)) return E_INVALIDARG;
            yo->cfg = c;
            return yo->AplicarTodo();
        }
        return DefWindowProcW(h, m, w, l);
    }

    void CrearVentana() {
        if (wnd) return;
        WNDCLASSW wc = {};
        wc.lpfnWndProc = Proc;
        wc.hInstance = g_mod;
        wc.lpszClassName = kClase;
        RegisterClassW(&wc);
        wnd = CreateWindowExW(0, kClase, L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, g_mod, nullptr);
        if (wnd) SetWindowLongPtrW(wnd, GWLP_USERDATA, (LONG_PTR)this);
    }

    static DWORD WINAPI Escuchar(void* p) {
        Tap* yo = (Tap*)p;
        CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        yo->svc->AdviseVisualTreeChange(static_cast<IVisualTreeServiceCallback*>(yo));
        CoUninitialize();
        yo->Release();
        return 0;
    }

public:
    STDMETHODIMP QueryInterface(REFIID id, void** o) override {
        if (id == __uuidof(IUnknown) || id == __uuidof(IObjectWithSite))
            *o = static_cast<IObjectWithSite*>(this);
        else if (id == __uuidof(IVisualTreeServiceCallback) || id == __uuidof(IVisualTreeServiceCallback2))
            *o = static_cast<IVisualTreeServiceCallback2*>(this);
        else { *o = nullptr; return E_NOINTERFACE; }
        AddRef();
        return S_OK;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return ++refs; }
    STDMETHODIMP_(ULONG) Release() override {
        long n = --refs;
        if (!n) delete this;
        return n;
    }

    STDMETHODIMP SetSite(IUnknown* s) override {
        if (site) { site->Release(); site = nullptr; }
        if (!s) return S_OK;
        site = s;
        site->AddRef();
        HRESULT hr = site->QueryInterface(__uuidof(IVisualTreeService3), (void**)&svc);
        if (FAILED(hr)) return hr;
        // Suscribirse desde este mismo hilo bloquearia la interfaz de Explorer.
        AddRef();
        HANDLE t = CreateThread(nullptr, 0, Escuchar, this, 0, nullptr);
        if (t) CloseHandle(t); else Release();
        return S_OK;
    }
    STDMETHODIMP GetSite(REFIID id, void** o) override {
        if (!site) { *o = nullptr; return E_FAIL; }
        return site->QueryInterface(id, o);
    }

    STDMETHODIMP OnVisualTreeChange(ParentChildRelation rel, VisualElement el, VisualMutationType m) override {
        // Una excepcion no puede salir hacia Explorer.
        try {
            if (m == Remove) {
                fondos.erase(el.Handle);
                rects.erase(el.Handle);
                Soltar(el.Handle);
                QuitarTrazo(el.Handle, false);
                for (auto it = originales.begin(); it != originales.end();)
                    it = it->first.first == el.Handle ? originales.erase(it) : std::next(it);
                return S_OK;
            }
            std::wstring tipo = el.Type ? el.Type : L"";
            std::wstring nombre = el.Name ? el.Name : L"";
            if (tipo.rfind(L"Taskbar.", 0) == 0 || fondos.count(rel.Parent))
                Log(L"+ %s #%s\n", tipo.c_str(), nombre.c_str());
            if (tipo == L"Taskbar.TaskbarBackground") {
                fondos.insert(el.Handle);
                CrearVentana();
            } else if (fondos.count(rel.Parent)) {
                if (nombre == L"BackgroundFill" || nombre == L"BackgroundStroke") {
                    bool linea = nombre == L"BackgroundStroke";
                    rects[el.Handle] = linea;
                    Aplicar(el.Handle, linea);
                } else {
                    fondos.insert(el.Handle);
                }
            }
        } catch (...) {}
        return S_OK;
    }
    STDMETHODIMP OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) override { return S_OK; }
};

class Fabrica : public IClassFactory {
public:
    STDMETHODIMP QueryInterface(REFIID id, void** o) override {
        if (id == __uuidof(IUnknown) || id == __uuidof(IClassFactory)) { *o = this; return S_OK; }
        *o = nullptr;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return 2; }
    STDMETHODIMP_(ULONG) Release() override { return 1; }
    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID id, void** o) override {
        *o = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        Tap* t = new (std::nothrow) Tap();
        if (!t) return E_OUTOFMEMORY;
        HRESULT hr = t->QueryInterface(id, o);
        t->Release();
        return hr;
    }
    STDMETHODIMP LockServer(BOOL) override { return S_OK; }
};
static Fabrica g_fabrica;

STDAPI DllGetClassObject(REFCLSID c, REFIID id, void** o) {
    if (c != CLSID_HKTDesk) { *o = nullptr; return CLASS_E_CLASSNOTAVAILABLE; }
    return g_fabrica.QueryInterface(id, o);
}
STDAPI DllCanUnloadNow() { return S_FALSE; }

BOOL WINAPI DllMain(HINSTANCE h, DWORD r, void*) {
    if (r == DLL_PROCESS_ATTACH) { g_mod = h; DisableThreadLibraryCalls(h); }
    return TRUE;
}
