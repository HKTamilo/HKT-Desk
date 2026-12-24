using System;
using System.Globalization;

namespace HKTDesk
{
    /// Calculadora del buscador: + - * / ^ % y paréntesis, con coma o punto decimal.
    public class Calculo
    {
        readonly string s;
        int i;
        Calculo(string t) { s = t; }

        /// Devuelve null si el texto no es una cuenta.
        public static string Resolver(string texto)
        {
            string t = texto.Replace(" ", "").Replace("×", "*").Replace("x", "*").Replace("X", "*").Replace("÷", "/").Replace(",", ".").TrimEnd('=');
            if (t.Length < 3 || t.Length > 80 || t.IndexOfAny("0123456789".ToCharArray()) < 0 || t.IndexOfAny("+-*/^%".ToCharArray(), 1) < 0) return null;
            var c = new Calculo(t);
            double v;
            try { v = c.Suma(); } catch (FormatException) { return null; }
            if (c.i != t.Length) return null;
            if (double.IsNaN(v) || double.IsInfinity(v)) return "No se puede dividir por cero";
            return Math.Round(v, 10).ToString("#,0.##########", new CultureInfo("es-CL"));
        }

        bool Hay(char c) { if (i < s.Length && s[i] == c) { i++; return true; } return false; }

        double Suma()
        {
            double v = Producto();
            for (;;) if (Hay('+')) v += Producto(); else if (Hay('-')) v -= Producto(); else return v;
        }

        double Producto()
        {
            double v = Signo();
            for (;;) if (Hay('*')) v *= Signo(); else if (Hay('/')) { double d = Signo(); v = d == 0 ? double.NaN : v / d; } else return v;
        }

        double Signo() { return Hay('-') ? -Signo() : Potencia(); }

        double Potencia()
        {
            double v = Valor();
            while (Hay('%')) v /= 100;
            return Hay('^') ? Math.Pow(v, Signo()) : v;
        }

        double Valor()
        {
            if (s.Length > 0 && Hay('('))
            {
                double v = Suma();
                if (!Hay(')')) throw new FormatException();
                return v;
            }
            int a = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
            double n;
            if (!double.TryParse(s.Substring(a, i - a), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n)) throw new FormatException();
            return n;
        }
    }
}
