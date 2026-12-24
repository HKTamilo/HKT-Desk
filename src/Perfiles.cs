using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;

namespace HKTDesk
{
    public class Perfil
    {
        public string Nombre { get; set; }
        public string Ajustes { get; set; }  // copia de Ajustes en JSON, sin los campos personales
        public bool SistemaClaro { get; set; }
        public bool AppsClaras { get; set; }
        public string Acento { get; set; }
        public int Alineacion { get; set; }
        public int Busqueda { get; set; }
        public int VistaTareas { get; set; }
        public bool Iconos { get; set; }
    }

    public static class Perfiles
    {
        public const int Maximo = 9; // uno por tecla numérica
        static readonly string[] Propios = { "Perfiles", "Notas", "Tareas", "Equipos", "GitHub", "TemaAuto", "HoraDia", "HoraNoche", "ColoresAntes", "AccesoDe", "IconoDe" };

        static IEnumerable<PropertyInfo> Campos()
        {
            return typeof(Ajustes).GetProperties().Where(p => !Propios.Contains(p.Name) && !p.Name.StartsWith("Inicio"));
        }

        static Ajustes Copiar(Ajustes de)
        {
            var js = new JavaScriptSerializer();
            var c = new Ajustes();
            foreach (var p in Campos()) p.SetValue(c, p.GetValue(de, null), null);
            return js.Deserialize<Ajustes>(js.Serialize(c)); // los widgets no deben compartir objetos
        }

        public static Perfil Capturar(string nombre)
        {
            return new Perfil
            {
                Nombre = nombre,
                Ajustes = new JavaScriptSerializer().Serialize(Copiar(Datos.A)),
                SistemaClaro = Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 1,
                AppsClaras = Reg.Entero(Reg.Tema, "AppsUseLightTheme", 1) == 1,
                Acento = Sistema.AcentoActual(),
                Alineacion = Reg.Entero(Reg.Avanzado, "TaskbarAl", 1),
                Busqueda = Reg.Entero(Reg.Busqueda, "SearchboxTaskbarMode", 2),
                VistaTareas = Reg.Entero(Reg.Avanzado, "ShowTaskViewButton", 1),
                Iconos = Iconos.Visibles
            };
        }

        /// Pasa los ajustes del perfil a los actuales, sin tocar notas, usuario de GitHub ni horario.
        public static void CargarAjustes(Perfil p)
        {
            var de = Copiar(new JavaScriptSerializer().Deserialize<Ajustes>(p.Ajustes));
            foreach (var c in Campos()) c.SetValue(Datos.A, c.GetValue(de, null), null);
        }

        /// Solo escribe lo que cambia. Con el tema automático encendido, manda la hora.
        public static void AplicarSistema(Perfil p)
        {
            if (!Datos.A.TemaAuto)
            {
                if ((Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 1) != p.SistemaClaro) Sistema.Tema("SystemUsesLightTheme", p.SistemaClaro);
                if ((Reg.Entero(Reg.Tema, "AppsUseLightTheme", 1) == 1) != p.AppsClaras) Sistema.Tema("AppsUseLightTheme", p.AppsClaras);
            }
            if (Sistema.AcentoActual() != p.Acento) Sistema.CambiarAcento(p.Acento);
            if (Reg.Entero(Reg.Avanzado, "TaskbarAl", 1) != p.Alineacion) Sistema.OpcionBarra(Reg.Avanzado, "TaskbarAl", p.Alineacion);
            if (Reg.Entero(Reg.Busqueda, "SearchboxTaskbarMode", 2) != p.Busqueda) Sistema.OpcionBarra(Reg.Busqueda, "SearchboxTaskbarMode", p.Busqueda);
            if (Reg.Entero(Reg.Avanzado, "ShowTaskViewButton", 1) != p.VistaTareas) Sistema.OpcionBarra(Reg.Avanzado, "ShowTaskViewButton", p.VistaTareas);
            if (Iconos.Visibles != p.Iconos) Iconos.Mostrar(p.Iconos);
        }
    }
}
