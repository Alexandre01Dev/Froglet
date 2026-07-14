package com.frogengine.froglet.run;

import com.intellij.openapi.project.Project;
import com.intellij.openapi.ui.ComboBox;
import com.intellij.openapi.ui.DialogWrapper;
import com.intellij.openapi.ui.ValidationInfo;
import com.intellij.ui.components.JBLabel;
import com.intellij.ui.components.JBScrollPane;
import com.intellij.ui.components.JBTextArea;
import com.intellij.ui.components.JBTextField;
import com.intellij.util.ui.FormBuilder;
import com.intellij.ui.DocumentAdapter;
import org.jetbrains.annotations.Nullable;

import javax.swing.JComponent;
import javax.swing.JPanel;
import java.awt.Dimension;
import java.util.List;
import javax.swing.event.DocumentEvent;

final class FrogletRunDialog extends DialogWrapper {
    private final ComboBox<String> mode = new ComboBox<>(new String[]{"VM", "IL"});
    private final JBTextField function = new JBTextField();
    private final JBTextArea arguments = new JBTextArea(4, 32);
    private final JBTextField maxInstructions = new JBTextField();
    private final JBTextField width = new JBTextField();
    private final JBTextField height = new JBTextField();
    private final JBTextField title = new JBTextField();
    private final JBLabel ilNotice = new JBLabel(
        "<html><b>Backend selected:</b> VM fallback " +
            "(whole-file IL module initializers are not implemented yet).</html>"
    );

    FrogletRunDialog(Project project) {
        super(project);
        setTitle("Run Froglet File");
        arguments.setLineWrap(false);
        mode.addActionListener(event -> updateMode());
        function.getDocument().addDocumentListener(new DocumentAdapter() {
            @Override protected void textChanged(DocumentEvent event) {
                updateMode();
            }
        });
        updateMode();
        init();
    }

    FrogletRunnerCommand.Options options() {
        FrogletRunnerCommand.Mode selected = mode.getSelectedIndex() == 1
            ? FrogletRunnerCommand.Mode.IL
            : FrogletRunnerCommand.Mode.VM;
        List<String> repeatedArguments = selected == FrogletRunnerCommand.Mode.IL && !function.getText().isBlank()
            ? arguments.getText().lines().map(String::strip).filter(value -> !value.isEmpty()).toList()
            : List.of();
        return new FrogletRunnerCommand.Options(
            selected,
            function.getText(),
            repeatedArguments,
            maxInstructions.getText(),
            width.getText(),
            height.getText(),
            title.getText()
        );
    }

    @Override protected @Nullable JComponent createCenterPanel() {
        JBScrollPane argumentPane = new JBScrollPane(arguments);
        argumentPane.setPreferredSize(new Dimension(420, 90));
        JPanel panel = FormBuilder.createFormBuilder()
            .addLabeledComponent("Mode:", mode)
            .addLabeledComponent("Strict IL function (optional):", function)
            .addLabeledComponent("Strict IL arguments (one --arg per line):", argumentPane)
            .addLabeledComponent("Maximum instructions:", maxInstructions)
            .addLabeledComponent("Window width:", width)
            .addLabeledComponent("Window height:", height)
            .addLabeledComponent("Window title:", title)
            .addComponent(ilNotice)
            .getPanel();
        return panel;
    }

    @Override protected @Nullable ValidationInfo doValidate() {
        ValidationInfo validation = positiveInteger(maxInstructions, "Maximum instructions");
        if (validation != null) return validation;
        validation = positiveInteger(width, "Window width");
        if (validation != null) return validation;
        validation = positiveInteger(height, "Window height");
        if (validation != null) return validation;
        return null;
    }

    private static @Nullable ValidationInfo positiveInteger(JBTextField field, String label) {
        if (field.getText().isBlank()) return null;
        try {
            if (Long.parseLong(field.getText().strip()) > 0) return null;
        } catch (NumberFormatException ignored) {
            // The validation below provides the user-facing explanation.
        }
        return new ValidationInfo(label + " must be a positive integer or empty.", field);
    }

    private void updateMode() {
        boolean il = mode.getSelectedIndex() == 1;
        function.setEnabled(il);
        boolean strictFunction = il && !function.getText().isBlank();
        arguments.setEnabled(strictFunction);
        ilNotice.setText(strictFunction
            ? "<html><b>Backend selected:</b> typed .NET IL. Strict function mode never falls back.</html>"
            : "<html><b>Backend selected:</b> VM fallback " +
                "(whole-file IL module initializers are not implemented yet).</html>");
        ilNotice.setVisible(il);
    }
}
