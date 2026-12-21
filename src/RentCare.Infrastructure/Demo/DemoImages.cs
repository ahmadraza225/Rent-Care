using System.Text;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Demo;

/// <summary>
/// Generates original SVG illustrations used as stand-ins for tenant/worker photos in demo mode.
/// Each image is clearly labelled "DEMO IMAGE" so it is never mistaken for a real upload.
/// </summary>
public static class DemoImages
{
    private static readonly (string Bg1, string Bg2, string Ink)[] Palettes =
    [
        ("#dfe7ef", "#c3d0dd", "#36506b"),
        ("#e7e2da", "#d2c8ba", "#5b4d3c"),
        ("#dde8e3", "#bfd3ca", "#2f5a4b"),
        ("#e6e4ee", "#cbc7da", "#463f66"),
        ("#e9e5df", "#d7cfc4", "#4f463b"),
    ];

    public static string Photo(MaintenanceCategory category, string caption, int variant = 0)
    {
        var (bg1, bg2, ink) = Palettes[Math.Abs(variant + (int)category) % Palettes.Length];
        var glyph = Glyph(category, ink);
        var safeCaption = System.Security.SecurityElement.Escape(caption);
        var svg = $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 480" width="640" height="480">
              <defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{bg1}"/><stop offset="1" stop-color="{bg2}"/></linearGradient></defs>
              <rect width="640" height="480" fill="url(#g)"/>
              <g opacity="0.18" stroke="{ink}" stroke-width="2">{Tiles(variant)}</g>
              <g transform="translate(320 220)">{glyph}</g>
              <rect x="0" y="420" width="640" height="60" fill="{ink}" opacity="0.85"/>
              <text x="24" y="457" font-family="Segoe UI, Arial, sans-serif" font-size="22" fill="#fff">{safeCaption}</text>
              <text x="616" y="457" font-family="Segoe UI, Arial, sans-serif" font-size="14" fill="#fff" text-anchor="end" opacity="0.8">DEMO IMAGE</text>
            </svg>
            """;
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }

    private static string Tiles(int variant)
    {
        var sb = new StringBuilder();
        var size = 60 + (variant % 3) * 20;
        for (var x = 0; x <= 640; x += size) sb.Append($"<line x1='{x}' y1='0' x2='{x}' y2='420'/>");
        for (var y = 0; y <= 420; y += size) sb.Append($"<line x1='0' y1='{y}' x2='640' y2='{y}'/>");
        return sb.ToString();
    }

    private static string Glyph(MaintenanceCategory c, string ink) => c switch
    {
        MaintenanceCategory.Plumbing =>
            $"<g fill='none' stroke='{ink}' stroke-width='14' stroke-linecap='round'><path d='M-150 -40 H-20 V60 H150'/><path d='M-20 -40 V-90'/></g><circle cx='-20' cy='95' r='10' fill='{ink}'/><circle cx='-20' cy='130' r='7' fill='{ink}' opacity='.7'/>",
        MaintenanceCategory.Electrical =>
            $"<path d='M20 -110 L-60 20 H0 L-20 110 L70 -20 H10 Z' fill='{ink}'/>",
        MaintenanceCategory.Heating =>
            $"<g fill='none' stroke='{ink}' stroke-width='12'><rect x='-140' y='-70' width='280' height='140' rx='14'/><path d='M-90 -70 V70 M-30 -70 V70 M30 -70 V70 M90 -70 V70'/></g>",
        MaintenanceCategory.AirConditioning =>
            $"<g fill='none' stroke='{ink}' stroke-width='12' stroke-linecap='round'><rect x='-150' y='-80' width='300' height='100' rx='16'/><path d='M-110 -10 H110'/><path d='M-80 50 q10 25 0 50 M0 50 q10 25 0 50 M80 50 q10 25 0 50'/></g>",
        MaintenanceCategory.Appliances =>
            $"<g fill='none' stroke='{ink}' stroke-width='12'><rect x='-100' y='-110' width='200' height='220' rx='14'/><circle cx='0' cy='20' r='55'/><path d='M-70 -75 H-20'/></g>",
        MaintenanceCategory.StructuralDamage =>
            $"<g fill='none' stroke='{ink}' stroke-width='10' stroke-linejoin='round'><rect x='-160' y='-110' width='320' height='220'/><path d='M-60 -110 L-20 -40 L-50 10 L10 60 L-10 110'/></g>",
        MaintenanceCategory.PestControl =>
            $"<g fill='{ink}'><ellipse cx='0' cy='10' rx='45' ry='70'/><circle cx='0' cy='-75' r='28'/></g><g stroke='{ink}' stroke-width='8' stroke-linecap='round'><path d='M-40 -10 L-100 -40 M-45 30 L-110 30 M-40 60 L-95 100 M40 -10 L100 -40 M45 30 L110 30 M40 60 L95 100'/></g>",
        MaintenanceCategory.Cleaning =>
            $"<g fill='none' stroke='{ink}' stroke-width='12' stroke-linecap='round'><path d='M60 -120 L-10 40'/><path d='M-60 30 H40 L60 110 H-80 Z'/></g>",
        _ => $"<g fill='none' stroke='{ink}' stroke-width='12' stroke-linecap='round'><path d='M-60 60 L60 -60'/><circle cx='75' cy='-75' r='30'/><path d='M-90 90 L-60 60'/></g>"
    };
}
