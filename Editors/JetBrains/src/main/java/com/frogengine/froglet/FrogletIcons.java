package com.frogengine.froglet;

import com.intellij.openapi.util.IconLoader;
import com.intellij.util.IconUtil;

import javax.swing.Icon;

public final class FrogletIcons {
    public static final Icon FILE = loadFileIcon();

    private FrogletIcons() {
    }

    private static Icon loadFileIcon() {
        Icon source = IconLoader.getIcon("/icons/frog_normal.png", FrogletIcons.class);
        return IconUtil.scale(source, null, 16.0f / source.getIconWidth());
    }
}
