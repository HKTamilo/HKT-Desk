// HKTDeskBarra.dll: se carga dentro de explorer.exe mediante la API de diagnostico XAML
// de Windows y cambia el fondo de la barra de tareas. No parchea codigo ni usa kernel.
//
// La app le habla con WM_COPYDATA a una ventana oculta de clase "HKTDeskBarraWnd3".
// Formato: modo|AARRGGBB|linea|radio|margen|iconos
//   modo: normal, transparente, color, vidrio (brillo y borde; el desenfoque lo pone la app detras)
//   iconos: 1 si se eleva el que esta bajo el mouse, 2 si los vecinos lo acompanan en ola
#include <windows.h>
#include <ocidl.h>
#include <oleauto.h>
#include <xamlOM.h>
#undef GetCurrentTime  // choca con un metodo de las animaciones XAML
#include <windows.ui.xaml.h>
#include <windows.ui.input.h>
#include <windows.ui.xaml.input.h>
#include <windows.ui.xaml.media.animation.h>
#include <windows.ui.xaml.media.media3d.h>
#include <wrl.h>
#include <windows.ui.xaml.media.h>
#include <windows.ui.xaml.shapes.h>
#include <windows.ui.xaml.markup.h>
#include <roapi.h>
#include <winstring.h>
#include <stdio.h>
#include <math.h>
#include <atomic>
#include <map>
#include <set>
#include <string>
#include <vector>

using ABI::Windows::UI::Xaml::Media::IBrush;
using ABI::Windows::UI::Xaml::Shapes::IShape;
using ABI::Windows::UI::Xaml::IUIElement;
using ABI::Windows::UI::Xaml::Media::Animation::IStoryboard;
using Microsoft::WRL::ComPtr;

// {6F0B7C52-3C1B-4B0E-9A57-2D1E5A6C9E41}
static const CLSID CLSID_HKTDesk =
    {0x6f0b7c52, 0x3c1b, 0x4b0e, {0x9a, 0x57, 0x2d, 0x1e, 0x5a, 0x6c, 0x9e, 0x41}};
#ifndef CLASE
#define CLASE L"HKTDeskBarraWnd3"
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
    int iconos = 0;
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

    static ComPtr<IInspectable> DesdeXaml(const wchar_t* xaml) {
        using namespace ABI::Windows::UI::Xaml::Markup;
        HSTRING_HEADER h1, h2;
        HSTRING clase, texto;
        ComPtr<IXamlReaderStatics> lector;
        ComPtr<IInspectable> obj;
        const wchar_t* n = RuntimeClass_Windows_UI_Xaml_Markup_XamlReader;
        if (SUCCEEDED(WindowsCreateStringReference(n, (UINT32)wcslen(n), &h1, &clase)) &&
            SUCCEEDED(WindowsCreateStringReference(xaml, (UINT32)wcslen(xaml), &h2, &texto)) &&
            SUCCEEDED(RoGetActivationFactory(clase, IID_PPV_ARGS(&lector))))
            lector->Load(texto, &obj);
        return obj;
    }
    static IBrush* Pincel(const wchar_t* xaml) {
        IBrush* b = nullptr;
        if (auto obj = DesdeXaml(xaml)) obj.CopyTo(__uuidof(IBrush), (void**)&b);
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

    // ---------- iconos que se elevan ----------
    struct Icono {
        InstanceHandle boton = 0;
        ComPtr<IUIElement> zona, dibujo;             // el boton recibe el mouse; se mueve solo el dibujo
        EventRegistrationToken entra = {}, sale = {}, cancela = {}, mueve = {};
        ComPtr<ABI::Windows::UI::Xaml::Media::Media3D::ICompositeTransform3D> ola;
        double nivel = 0, meta = 0;                  // 0 en reposo, 1 justo bajo el mouse
        ComPtr<IStoryboard> sube, baja;              // se crean la primera vez que hacen falta
        bool preparado = false;
    };
    std::map<InstanceHandle, Icono> iconos;          // por el dibujo
    std::map<InstanceHandle, InstanceHandle> dentro; // elemento -> boton que lo contiene
    std::vector<InstanceHandle> pendientes;

    ComPtr<IUIElement> Elemento(InstanceHandle o) {
        ComPtr<IXamlDiagnostics> d;
        ComPtr<IInspectable> obj;
        ComPtr<IUIElement> e;
        if (SUCCEEDED(site->QueryInterface(IID_PPV_ARGS(&d))) && SUCCEEDED(d->GetIInspectableFromHandle(o, &obj)) && obj)
            obj.As(&e);
        return e;
    }

    static ComPtr<IStoryboard> Animacion(const wchar_t* xaml, IInspectable* destino) {
        using namespace ABI::Windows::UI::Xaml::Media::Animation;
        ComPtr<IStoryboard> s;
        ComPtr<IStoryboardStatics> f;
        ComPtr<ABI::Windows::UI::Xaml::IDependencyObject> d;
        ComPtr<ABI::Windows::Foundation::Collections::IVector<Timeline*>> partes;
        HSTRING_HEADER h;
        HSTRING clase;
        const wchar_t* n = RuntimeClass_Windows_UI_Xaml_Media_Animation_Storyboard;
        auto obj = DesdeXaml(xaml);
        if (!obj || FAILED(obj.As(&s)) || FAILED(destino->QueryInterface(IID_PPV_ARGS(&d))) ||
            FAILED(WindowsCreateStringReference(n, (UINT32)wcslen(n), &h, &clase)) ||
            FAILED(RoGetActivationFactory(clase, IID_PPV_ARGS(&f))) || FAILED(s->get_Children(&partes))) return nullptr;
        unsigned int c = 0;
        partes->get_Size(&c);
        for (unsigned int i = 0; i < c; i++) {
            ComPtr<ITimeline> t;
            if (FAILED(partes->GetAt(i, &t)) || FAILED(f->SetTarget(t.Get(), d.Get()))) return nullptr;
        }
        return s;
    }

    bool Preparar(Icono& i) {
        if (i.preparado) return i.sube && i.baja;
        i.preparado = true;
        // Windows anima RenderTransform de estos iconos. Transform3D es aparte y no interfiere.
        ComPtr<ABI::Windows::UI::Xaml::IUIElement3> e;
        ComPtr<ABI::Windows::UI::Xaml::Media::Media3D::ITransform3D> previa, nueva;
        ABI::Windows::Foundation::Size m = {};
        if (FAILED(i.dibujo.As(&e)) || FAILED(e->get_Transform3D(&previa)) || previa) return false;
        i.dibujo->get_RenderSize(&m);
        std::wstring x = L"<CompositeTransform3D " XAML_NS L" CenterX='" + std::to_wstring(m.Width / 2) +
            L"' CenterY='" + std::to_wstring(m.Height * 0.9f) + L"'/>";
        auto t = DesdeXaml(x.c_str());
        if (!t || FAILED(t.As(&nueva))) { Log(L"sin Transform3D\n"); return false; }
        auto sube = Animacion(L"<Storyboard " XAML_NS L">"
            L"<DoubleAnimation Storyboard.TargetProperty='TranslateY' To='-5' Duration='0:0:0.3'><DoubleAnimation.EasingFunction><BackEase EasingMode='EaseOut' Amplitude='0.6'/></DoubleAnimation.EasingFunction></DoubleAnimation>"
            L"<DoubleAnimation Storyboard.TargetProperty='ScaleX' To='1.16' Duration='0:0:0.3'><DoubleAnimation.EasingFunction><BackEase EasingMode='EaseOut' Amplitude='0.6'/></DoubleAnimation.EasingFunction></DoubleAnimation>"
            L"<DoubleAnimation Storyboard.TargetProperty='ScaleY' To='1.16' Duration='0:0:0.3'><DoubleAnimation.EasingFunction><BackEase EasingMode='EaseOut' Amplitude='0.6'/></DoubleAnimation.EasingFunction></DoubleAnimation></Storyboard>", t.Get());
        auto baja = Animacion(L"<Storyboard " XAML_NS L">"
            L"<DoubleAnimation Storyboard.TargetProperty='TranslateY' To='0' Duration='0:0:0.36'><DoubleAnimation.EasingFunction><CubicEase EasingMode='EaseOut'/></DoubleAnimation.EasingFunction></DoubleAnimation>"
            L"<DoubleAnimation Storyboard.TargetProperty='ScaleX' To='1' Duration='0:0:0.36'><DoubleAnimation.EasingFunction><CubicEase EasingMode='EaseOut'/></DoubleAnimation.EasingFunction></DoubleAnimation>"
            L"<DoubleAnimation Storyboard.TargetProperty='ScaleY' To='1' Duration='0:0:0.36'><DoubleAnimation.EasingFunction><CubicEase EasingMode='EaseOut'/></DoubleAnimation.EasingFunction></DoubleAnimation></Storyboard>", t.Get());
        if (!sube || !baja) { Log(L"no se pudo crear la animacion\n"); return false; }
        HRESULT hr = e->put_Transform3D(nueva.Get());
        Log(L"Transform3D hr=%08X medida %.0fx%.0f\n", hr, m.Width, m.Height);
        if (FAILED(hr)) return false;
        i.sube = sube;
        i.baja = baja;
        return true;
    }

    void Mover(InstanceHandle dibujo, bool arriba) {
        auto it = iconos.find(dibujo);
        if (it == iconos.end()) return;
        Icono& i = it->second;
        if (arriba) {
            BOOL anima = TRUE; // la opcion de Windows que apaga los efectos de animacion
            SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &anima, 0);
            if (cfg.iconos != 1 || !anima || !Preparar(i)) return;
            HRESULT hr = i.sube->Begin();
            Log(L"sube hr=%08X\n", hr);
        } else if (cfg.iconos == 2) {
            for (auto& o : iconos) o.second.meta = 0;
            Arrancar();
        } else if (i.baja) i.baja->Begin();
    }

    // ---------- ola: cada icono crece segun que tan cerca esta el mouse ----------
    EventRegistrationToken cuadro = {};
    bool andando = false;
    LARGE_INTEGER antes = {};

    static ComPtr<ABI::Windows::UI::Xaml::Media::ICompositionTargetStatics> Cuadros() {
        ComPtr<ABI::Windows::UI::Xaml::Media::ICompositionTargetStatics> c;
        HSTRING_HEADER h;
        HSTRING clase;
        const wchar_t* n = RuntimeClass_Windows_UI_Xaml_Media_CompositionTarget;
        if (SUCCEEDED(WindowsCreateStringReference(n, (UINT32)wcslen(n), &h, &clase)))
            RoGetActivationFactory(clase, IID_PPV_ARGS(&c));
        return c;
    }

    bool PrepararOla(Icono& i) {
        if (i.ola) return true;
        if (i.preparado) return false;
        i.preparado = true;
        ComPtr<ABI::Windows::UI::Xaml::IUIElement3> e;
        ComPtr<ABI::Windows::UI::Xaml::Media::Media3D::ITransform3D> previa, nueva;
        ABI::Windows::Foundation::Size m = {};
        if (FAILED(i.dibujo.As(&e)) || FAILED(e->get_Transform3D(&previa)) || previa) return false;
        i.dibujo->get_RenderSize(&m);
        std::wstring x = L"<CompositeTransform3D " XAML_NS L" CenterX='" + std::to_wstring(m.Width / 2) +
            L"' CenterY='" + std::to_wstring(m.Height * 0.9f) + L"'/>";
        auto t = DesdeXaml(x.c_str());
        if (!t || FAILED(t.As(&nueva)) || FAILED(e->put_Transform3D(nueva.Get()))) return false;
        return SUCCEEDED(nueva.As(&i.ola));
    }

    void Ola(ABI::Windows::UI::Xaml::Input::IPointerRoutedEventArgs* a) {
        if (cfg.iconos != 2) return;
        BOOL anima = TRUE;
        SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &anima, 0);
        if (!anima) return;
        for (auto& o : iconos) {
            Icono& i = o.second;
            i.meta = 0;
            ComPtr<ABI::Windows::UI::Input::IPointerPoint> p;
            ABI::Windows::Foundation::Point donde = {};
            ABI::Windows::Foundation::Size m = {};
            // Falla con los iconos de la barra de otro monitor: esos se quedan quietos.
            if (FAILED(a->GetCurrentPoint(i.zona.Get(), &p)) || !p || FAILED(p->get_Position(&donde))) continue;
            i.zona->get_RenderSize(&m);
            const double alcance = 105;
            double d = fabs(donde.X - m.Width / 2);
            if (d >= alcance || donde.Y < -60 || donde.Y > 110) continue;
            double c = cos(1.5707963 * d / alcance);
            i.meta = c * c;
        }
        Arrancar();
    }

    void Arrancar() {
        using namespace Microsoft::WRL;
        if (andando) return;
        auto c = Cuadros();
        auto f = Callback<Implements<RuntimeClassFlags<ClassicCom>, ABI::Windows::Foundation::IEventHandler<IInspectable*>, FtmBase>>(
            [this](IInspectable*, IInspectable*) -> HRESULT {
                try { Cuadro(); } catch (...) {}
                return S_OK;
            });
        QueryPerformanceCounter(&antes);
        if (c && f && SUCCEEDED(c->add_Rendering(f.Get(), &cuadro))) andando = true;
    }

    void Cuadro() {
        LARGE_INTEGER ahora, hz;
        QueryPerformanceCounter(&ahora);
        QueryPerformanceFrequency(&hz);
        double dt = min(0.05, (double)(ahora.QuadPart - antes.QuadPart) / hz.QuadPart);
        antes = ahora;
        bool sigue = false;
        for (auto& o : iconos) {
            Icono& i = o.second;
            if (i.nivel == i.meta || (i.meta > 0 && !PrepararOla(i)) || !i.ola) { if (!i.ola) i.nivel = i.meta = 0; continue; }
            i.nivel += (i.meta - i.nivel) * (1 - exp(-dt * (i.meta > i.nivel ? 20 : 12)));
            if (fabs(i.meta - i.nivel) < 0.004) i.nivel = i.meta; else sigue = true;
            i.ola->put_ScaleX(1 + 0.36 * i.nivel);
            i.ola->put_ScaleY(1 + 0.36 * i.nivel);
            i.ola->put_TranslateY(-5 * i.nivel);
        }
        if (!sigue) {
            if (auto c = Cuadros()) c->remove_Rendering(cuadro);
            andando = false;
        }
    }

    // Deja el icono como estaba. Con olvidar, tambien suelta los eventos del mouse.
    void Quitar(Icono& i, bool olvidar) {
        if (i.sube) {
            i.sube->Stop();
            i.baja->Stop();
            ComPtr<ABI::Windows::UI::Xaml::IUIElement3> e;
            if (SUCCEEDED(i.dibujo.As(&e))) e->put_Transform3D(nullptr);
        }
        if (i.ola) {
            ComPtr<ABI::Windows::UI::Xaml::IUIElement3> e;
            if (SUCCEEDED(i.dibujo.As(&e))) e->put_Transform3D(nullptr);
            i.ola.Reset();
        }
        i.nivel = i.meta = 0;
        i.sube.Reset();
        i.baja.Reset();
        i.preparado = false;
        if (!olvidar) return;
        i.zona->remove_PointerEntered(i.entra);
        i.zona->remove_PointerExited(i.sale);
        i.zona->remove_PointerCanceled(i.cancela);
        i.zona->remove_PointerMoved(i.mueve);
    }

    void Enganchar(InstanceHandle dibujo) {
        using namespace ABI::Windows::UI::Xaml::Input;
        using namespace Microsoft::WRL;
        auto d = dentro.find(dibujo);
        if (d == dentro.end() || iconos.count(dibujo)) return;
        Icono i;
        i.boton = d->second;
        i.zona = Elemento(i.boton);
        i.dibujo = Elemento(dibujo);
        if (!i.zona || !i.dibujo) return;
        auto hacer = [&](bool arriba) {
            // El modulo no se descarga nunca, asi que el puntero sigue siendo valido.
            return Callback<Implements<RuntimeClassFlags<ClassicCom>, IPointerEventHandler, FtmBase>>(
                [this, dibujo, arriba](IInspectable*, IPointerRoutedEventArgs*) -> HRESULT {
                    try { Mover(dibujo, arriba); } catch (...) {}
                    return S_OK;
                });
        };
        auto sube = hacer(true), baja = hacer(false);
        if (!sube || !baja || FAILED(i.zona->add_PointerEntered(sube.Get(), &i.entra))) return;
        i.zona->add_PointerExited(baja.Get(), &i.sale);
        i.zona->add_PointerCanceled(baja.Get(), &i.cancela);
        auto ola = Callback<Implements<RuntimeClassFlags<ClassicCom>, IPointerEventHandler, FtmBase>>(
            [this](IInspectable*, IPointerRoutedEventArgs* a) -> HRESULT {
                try { Ola(a); } catch (...) {}
                return S_OK;
            });
        if (ola) i.zona->add_PointerMoved(ola.Get(), &i.mueve);
        iconos[dibujo] = i;
        Log(L"icono enganchado, van %u\n", (unsigned)iconos.size());
    }

    static bool EsBoton(const std::wstring& t) {
        return t == L"Taskbar.TaskListButton" || t == L"Taskbar.ExperienceToggleButton" || t == L"Taskbar.SearchBoxButton";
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
        if (p.size() != 6 || p[1].size() != 8) return false;
        if (p[1].find_first_not_of(L"0123456789abcdefABCDEF") != std::wstring::npos) return false;
        c->modo = p[0];
        c->color = p[1];
        c->linea = p[2] == L"1";
        c->radio = min(24, max(0, _wtoi(p[3].c_str())));
        c->margen = min(600, max(0, _wtoi(p[4].c_str())));
        c->iconos = min(2, max(0, _wtoi(p[5].c_str())));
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
            bool cambia = yo->cfg.iconos != c.iconos;
            yo->cfg = c;
            if (cambia) for (auto& i : yo->iconos) yo->Quitar(i.second, false);
            return yo->AplicarTodo();
        }
        if (m == WM_APP && yo) {
            // Fuera del aviso del arbol visual, que no es buen momento para tocar elementos nuevos.
            try {
                std::vector<InstanceHandle> v;
                v.swap(yo->pendientes);
                for (auto o : v) yo->Enganchar(o);
            } catch (...) {}
            return 0;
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
        if (wnd && !pendientes.empty()) PostMessageW(wnd, WM_APP, 0, 0);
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
                for (auto it = iconos.begin(); it != iconos.end();)
                    if (it->first == el.Handle || it->second.boton == el.Handle) { Quitar(it->second, true); it = iconos.erase(it); }
                    else ++it;
                dentro.erase(el.Handle);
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
            auto padre = dentro.find(rel.Parent);
            if (EsBoton(tipo)) dentro[el.Handle] = el.Handle;
            else if (padre != dentro.end()) {
                dentro[el.Handle] = padre->second;
                Log(L"  en boton: %s #%s\n", tipo.c_str(), nombre.c_str());
                if (nombre == L"Icon") {
                    pendientes.push_back(el.Handle);
                    if (wnd) PostMessageW(wnd, WM_APP, 0, 0);
                }
            }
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
