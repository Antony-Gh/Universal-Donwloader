using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace UniversalDownloader.Avalonia;

public record ThemePalette(
    string Id,
    string Name,
    string WindowBackground,
    string SidebarBackground,
    string HeaderBackground,
    string CardBackground,
    string SubCardBackground,
    string InputBackground,
    string BorderBrush,
    string AccentColor,
    string SecondaryAccent
);

/// <summary>
/// Dynamic Fluent theme and accent palette manager for Avalonia desktop app.
/// Supports Fluent Midnight (Default), AMOLED True Black, Nord Frost, Cyberpunk Neon, Catppuccin Mocha, and Emerald Matrix.
/// </summary>
public static class ThemeManager
{
    public static readonly IReadOnlyList<ThemePalette> Palettes =
    [
        new("default", "Fluent Midnight", "#0B111E", "#0E1525", "#0D1422", "#131B2E", "#162036", "#0F1626", "#1F2D4A", "#1D9BF0", "#2563EB"),
        new("amoled", "AMOLED Black", "#000000", "#050507", "#040406", "#09090B", "#111115", "#070709", "#1E1E24", "#38BDF8", "#3B82F6"),
        new("nord", "Nord Frost", "#242933", "#292E39", "#272C37", "#2E3440", "#3B4252", "#262B36", "#434C5E", "#88C0D0", "#81A1C1"),
        new("cyberpunk", "Cyberpunk Neon", "#0D0221", "#12042B", "#100326", "#1B063A", "#23094A", "#14042E", "#3B0D70", "#00F0FF", "#F43F5E"),
        new("catppuccin", "Catppuccin Mocha", "#11111B", "#181825", "#151521", "#1E1E2E", "#26263A", "#161622", "#313244", "#89B4FA", "#CBA6F7"),
        new("emerald", "Emerald Matrix", "#02140D", "#041C12", "#03180F", "#062E1E", "#093B27", "#031F14", "#0B4A31", "#10B981", "#34D399"),
    ];

    public static ThemePalette GetPalette(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return Palettes[0];
        return Palettes.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Palettes[0];
    }

    public static void ApplyTheme(Window window, string themeId)
    {
        var palette = GetPalette(themeId);
        try
        {
            window.Background = Brush.Parse(palette.WindowBackground);

            if (Application.Current?.Resources is { } res)
            {
                res["AppBgBrush"] = Brush.Parse(palette.WindowBackground);
                res["SidebarBgBrush"] = Brush.Parse(palette.SidebarBackground);
                res["HeaderBgBrush"] = Brush.Parse(palette.HeaderBackground);
                res["CardBgBrush"] = Brush.Parse(palette.CardBackground);
                res["SubCardBgBrush"] = Brush.Parse(palette.SubCardBackground);
                res["InputBgBrush"] = Brush.Parse(palette.InputBackground);
                res["BorderSubtleBrush"] = Brush.Parse(palette.BorderBrush);
                res["PrimaryAccentBrush"] = Brush.Parse(palette.AccentColor);
                res["SecondaryAccentBrush"] = Brush.Parse(palette.SecondaryAccent);
            }

            ApplyPaletteToVisualTree(window, palette);
        }
        catch
        {
            // Fallback gracefully on parsing errors
        }
    }

    private static void ApplyPaletteToVisualTree(Control root, ThemePalette palette)
    {
        var cardBrush = Brush.Parse(palette.CardBackground);
        var subCardBrush = Brush.Parse(palette.SubCardBackground);
        var borderBrush = Brush.Parse(palette.BorderBrush);

        foreach (var control in root.GetLogicalDescendants())
        {
            if (control is Border border)
            {
                if (border.Classes.Contains("card"))
                {
                    border.Background = cardBrush;
                    border.BorderBrush = borderBrush;
                    continue;
                }
                if (border.Classes.Contains("subcard"))
                {
                    border.Background = subCardBrush;
                    border.BorderBrush = borderBrush;
                    continue;
                }

                if (border.Background is ISolidColorBrush scb)
                {
                    string hex = scb.Color.ToString();
                    if (hex.Equals("#FF1E1E24", StringComparison.OrdinalIgnoreCase) ||
                        hex.Equals("#FF131B2E", StringComparison.OrdinalIgnoreCase) ||
                        hex.Equals("#FF09090B", StringComparison.OrdinalIgnoreCase) ||
                        hex.Equals("#FF2E3440", StringComparison.OrdinalIgnoreCase) ||
                        hex.Equals("#FF3B4252", StringComparison.OrdinalIgnoreCase) ||
                        hex.Equals("#FF1B063A", StringComparison.OrdinalIgnoreCase) ||
                        hex.Equals("#FF1E1E2E", StringComparison.OrdinalIgnoreCase) ||
                        hex.Equals("#FF181825", StringComparison.OrdinalIgnoreCase) ||
                        hex.Equals("#FF062E1E", StringComparison.OrdinalIgnoreCase))
                    {
                        border.Background = cardBrush;
                        border.BorderBrush = borderBrush;
                    }
                }
            }
        }
    }
}
