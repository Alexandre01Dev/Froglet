package com.frogengine.froglet.project;

import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.intellij.openapi.util.TextRange;
import com.intellij.openapi.vfs.VfsUtilCore;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.patterns.PlatformPatterns;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.PsiManager;
import com.intellij.psi.PsiReference;
import com.intellij.psi.PsiReferenceBase;
import com.intellij.psi.PsiReferenceContributor;
import com.intellij.psi.PsiReferenceProvider;
import com.intellij.util.ProcessingContext;
import org.jetbrains.annotations.NotNull;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletProjectReferenceContributor extends PsiReferenceContributor {
    @Override public void registerReferenceProviders(@NotNull com.intellij.psi.PsiReferenceRegistrar registrar) {
        registrar.registerReferenceProvider(
            PlatformPatterns.psiElement().withElementType(FrogletProjectTokenTypes.IDENTIFIER),
            new PsiReferenceProvider() {
                @Override public PsiReference @NotNull [] getReferencesByElement(
                    @NotNull PsiElement element,
                    @NotNull ProcessingContext context
                ) {
                    return new PsiReference[]{new PsiReferenceBase<>(
                        element,
                        TextRange.from(0, element.getTextLength()),
                        true
                    ) {
                        @Override public PsiElement resolve() {
                            String source = element.getContainingFile().getText();
                            int lineStart = source.lastIndexOf('\n', Math.max(0, element.getTextOffset() - 1)) + 1;
                            int lineEnd = source.indexOf('\n', element.getTextOffset());
                            if (lineEnd < 0) lineEnd = source.length();
                            String line = source.substring(lineStart, lineEnd).split("#", 2)[0].strip();
                            PsiElement startup = resolveStartup(element, line, lineStart);
                            if (startup != null) return startup;
                            var matcher = java.util.regex.Pattern.compile(
                                "^include\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\s*;?$"
                            ).matcher(line);
                            return matcher.matches()
                                ? FrogletInterfaceSupport.findModuleFile(element.getProject(), matcher.group(1))
                                : null;
                        }

                        private PsiElement resolveStartup(PsiElement element, String line, int lineStart) {
                            Matcher matcher = Pattern.compile(
                                "^startup\\s+(\\S+)\\s+(root|function|event)(?:\\s+(\\S+))?\\s*;?$"
                            ).matcher(line);
                            if (!matcher.matches()) return null;
                            int relativeOffset = element.getTextOffset() - lineStart;
                            int pathStart = line.indexOf(matcher.group(1));
                            int pathEnd = pathStart + matcher.group(1).length();
                            int targetStart = matcher.group(3) == null ? -1 : line.lastIndexOf(matcher.group(3));
                            boolean onPath = relativeOffset >= pathStart && relativeOffset < pathEnd;
                            boolean onTarget = targetStart >= 0 && relativeOffset >= targetStart &&
                                relativeOffset < targetStart + matcher.group(3).length();
                            if (!onPath && !onTarget) return null;
                            VirtualFile manifest = element.getContainingFile().getVirtualFile();
                            if (manifest == null || manifest.getParent() == null) return null;
                            VirtualFile target = manifest.getParent().findFileByRelativePath(matcher.group(1));
                            if (target == null) return null;
                            PsiFile targetPsi = PsiManager.getInstance(element.getProject()).findFile(target);
                            if (targetPsi == null) return null;
                            if (onPath || "root".equals(matcher.group(2))) return targetPsi;
                            if ("function".equals(matcher.group(2))) {
                                for (FrogletFunctionDeclaration declaration :
                                    com.intellij.psi.util.PsiTreeUtil.findChildrenOfType(targetPsi, FrogletFunctionDeclaration.class)) {
                                    if (matcher.group(3).equals(declaration.getName())) return declaration;
                                }
                            }
                            if ("event".equals(matcher.group(2))) {
                                String targetName = matcher.group(3);
                                String text = targetPsi.getText();
                                Matcher event = Pattern.compile("(?m)^\\s*event\\s+" + Pattern.quote(targetName) + "\\b")
                                    .matcher(text);
                                if (event.find()) return targetPsi.findElementAt(event.start());
                                for (String module : FrogletInterfaceSupport.registeredModules(
                                    element.getProject()).keySet()) {
                                    var nativeEvent = FrogletInterfaceSupport.findEvent(
                                        element.getProject(), module, targetName);
                                    if (nativeEvent != null) return nativeEvent;
                                }
                            }
                            return null;
                        }
                    }};
                }
            }
        );
    }
}
