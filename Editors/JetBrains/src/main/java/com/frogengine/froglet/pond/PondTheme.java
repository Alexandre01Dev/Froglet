package com.frogengine.froglet.pond;

import com.intellij.ide.ui.LafManager;
import com.intellij.ide.ui.laf.UIThemeLookAndFeelInfo;
import com.intellij.openapi.editor.colors.EditorColorsManager;
import com.intellij.openapi.editor.colors.EditorColorsScheme;
import com.intellij.ui.ColorUtil;
import com.intellij.ui.JBColor;
import com.intellij.ui.scale.JBUIScale;
import com.intellij.util.ui.JBUI;
import com.intellij.util.ui.NamedColorUtil;
import com.intellij.util.ui.UIUtil;
import java.awt.Color;
import java.awt.Font;
import java.util.LinkedHashMap;
import java.util.Locale;
import java.util.Map;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/** The IDE's look as a {@code theme} message: the editor's colours, the focus colour, the UI font. */
final class PondTheme {

    private PondTheme() {}

    static @NotNull String hex(@Nullable Color color, @NotNull String fallback) {
        if (color == null) {
            return fallback;
        }
        return String.format(Locale.ROOT, "#%02x%02x%02x", color.getRed(), color.getGreen(), color.getBlue());
    }

    static @NotNull String background() {
        EditorColorsScheme scheme = EditorColorsManager.getInstance().getGlobalScheme();
        return hex(scheme.getDefaultBackground(), "#1e1f22");
    }

    static @NotNull String message() {
        EditorColorsScheme scheme = EditorColorsManager.getInstance().getGlobalScheme();
        Color background = scheme.getDefaultBackground();
        boolean dark = background != null ? ColorUtil.isDark(background) : !JBColor.isBright();
        boolean highContrast = false;
        UIThemeLookAndFeelInfo laf = LafManager.getInstance().getCurrentUIThemeLookAndFeel();
        if (laf != null) {
            String name = laf.getName().toLowerCase(Locale.ROOT);
            highContrast = name.contains("high contrast") || name.contains("highcontrast");
        }
        String kind = highContrast ? (dark ? "hc-dark" : "hc-light") : (dark ? "dark" : "light");

        Map<String, String> colors = new LinkedHashMap<>();
        colors.put("background", hex(background, dark ? "#1e1f22" : "#ffffff"));
        colors.put("foreground", hex(scheme.getDefaultForeground(), dark ? "#bcbec4" : "#080808"));
        colors.put("accent", hex(JBUI.CurrentTheme.Focus.focusColor(), dark ? "#3574f0" : "#3574f0"));
        colors.put("border", hex(JBColor.border(), dark ? "#393b40" : "#ebecf0"));
        colors.put("muted", hex(NamedColorUtil.getInactiveTextColor(), dark ? "#6f737a" : "#818594"));

        Font font = UIUtil.getLabelFont();
        float scale = JBUIScale.scale(1f);
        double size = font.getSize2D() / (scale > 0 ? scale : 1f);
        return PondProtocol.theme(kind, colors, font.getFamily(), Math.round(size * 2) / 2.0);
    }
}
