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
    private final boolean hasCore;
    private final ComboBox<String> mode = new ComboBox<>(new String[]{
        "VM", "IL", "Native (CLI default)", "Native (dev build)", "Web build"
    });
    private final ComboBox<String> startupTarget = new ComboBox<>(new String[]{
        "Use manifest startup", "Root", "Function", "Event"
    });
    private final ComboBox<String> ilBudgetMode = new ComboBox<>(new String[]{
        "Off (recommended performance default)",
        "Safe (low overhead, approximate)",
        "Exact (deterministic, higher overhead)"
    });
    private final JBTextField function = new JBTextField();
    private final JBTextField event = new JBTextField();
    private final JBTextArea arguments = new JBTextArea(4, 32);
    private final JBTextField maxInstructions = new JBTextField();
    private final JBTextField width = new JBTextField();
    private final JBTextField height = new JBTextField();
    private final JBTextField title = new JBTextField();
    private final JBLabel ilNotice = new JBLabel();

    FrogletRunDialog(Project project, boolean hasCore) {
        super(project);
        this.hasCore = hasCore;
        if (!hasCore) mode.setSelectedIndex(FrogletRunnerCommand.Mode.NATIVE.ordinal());
        setTitle("Run Froglet File");
        arguments.setLineWrap(false);
        mode.addActionListener(event -> updateMode());
        ilBudgetMode.addActionListener(event -> updateMode());
        function.getDocument().addDocumentListener(new DocumentAdapter() {
            @Override protected void textChanged(DocumentEvent event) {
                updateMode();
            }
        });
        event.getDocument().addDocumentListener(new DocumentAdapter() {
            @Override protected void textChanged(DocumentEvent event) {
                updateMode();
            }
        });
        startupTarget.addActionListener(event -> updateMode());
        updateMode();
        init();
    }

    FrogletRunnerCommand.Options options() {
        FrogletRunnerCommand.Mode selected = selectedMode();
        boolean functionSelected = startupTarget.getSelectedIndex() == 2 && !function.getText().isBlank();
        boolean eventSelected = startupTarget.getSelectedIndex() == 3 && !event.getText().isBlank();
        List<String> repeatedArguments = functionSelected || eventSelected
            ? arguments.getText().lines().map(String::strip).filter(value -> !value.isEmpty()).toList()
            : List.of();
        FrogletRunnerCommand.BudgetMode selectedBudget = selected == FrogletRunnerCommand.Mode.IL
            ? FrogletRunnerCommand.BudgetMode.values()[ilBudgetMode.getSelectedIndex()]
            : FrogletRunnerCommand.BudgetMode.OFF;
        return new FrogletRunnerCommand.Options(
            selected,
            functionSelected ? function.getText() : "",
            eventSelected ? event.getText() : "",
            startupTarget.getSelectedIndex() == 1,
            repeatedArguments,
            selectedBudget,
            selected == FrogletRunnerCommand.Mode.VM || selectedBudget != FrogletRunnerCommand.BudgetMode.OFF
                ? maxInstructions.getText()
                : "",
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
            .addLabeledComponent("Startup target:", startupTarget)
            .addLabeledComponent("Function (optional):", function)
            .addLabeledComponent("Event (qualified, optional):", event)
            .addLabeledComponent("Scalar target arguments (one --arg per line):", argumentPane)
            .addLabeledComponent("IL instruction budget:", ilBudgetMode)
            .addLabeledComponent("Maximum instructions:", maxInstructions)
            .addLabeledComponent("Window width:", width)
            .addLabeledComponent("Window height:", height)
            .addLabeledComponent("Window title:", title)
            .addComponent(ilNotice)
            .getPanel();
        return panel;
    }

    @Override protected @Nullable ValidationInfo doValidate() {
        boolean vm = mode.getSelectedIndex() == 0;
        boolean budgetRequired = mode.getSelectedIndex() == 1 && ilBudgetMode.getSelectedIndex() != 0;
        ValidationInfo validation = vm
            ? positiveInteger(maxInstructions, "Maximum VM instructions")
            : budgetRequired ? requiredPositiveInteger(maxInstructions, "Maximum IL instructions") : null;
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

    private static @Nullable ValidationInfo requiredPositiveInteger(JBTextField field, String label) {
        if (field.getText().isBlank()) {
            return new ValidationInfo(label + " is required for safe or exact budgeting.", field);
        }
        return positiveInteger(field, label);
    }

    private FrogletRunnerCommand.Mode selectedMode() {
        return FrogletRunnerCommand.Mode.values()[Math.max(0, mode.getSelectedIndex())];
    }

    private void updateMode() {
        boolean il = mode.getSelectedIndex() == 1;
        boolean vm = mode.getSelectedIndex() == 0;
        boolean core = selectedMode().coreRuns();
        boolean ilBudgetEnabled = il && ilBudgetMode.getSelectedIndex() != 0;
        boolean functionSelected = startupTarget.getSelectedIndex() == 2 && !function.getText().isBlank();
        boolean eventSelected = startupTarget.getSelectedIndex() == 3 && !event.getText().isBlank();
        arguments.setEnabled(functionSelected || eventSelected);
        ilBudgetMode.setEnabled(il);
        maxInstructions.setEnabled(vm || ilBudgetEnabled);
        width.setEnabled(core);
        height.setEnabled(core);
        title.setEnabled(core);
        maxInstructions.setToolTipText(il
            ? ilBudgetEnabled
                ? "Positive IL limit. Safe is approximate; exact matches VM instruction accounting."
                : "No IL counter, wrapper, or checks are generated; recommended for performance."
            : "Applied independently to VM module initialization and a selected VM function invocation.");
        FrogletRunnerCommand.BudgetMode selectedBudget = il
            ? FrogletRunnerCommand.BudgetMode.values()[ilBudgetMode.getSelectedIndex()]
            : FrogletRunnerCommand.BudgetMode.OFF;
        FrogletRunnerCommand.Options current = new FrogletRunnerCommand.Options(
            selectedMode(),
            functionSelected ? function.getText() : "",
            eventSelected ? event.getText() : "",
            startupTarget.getSelectedIndex() == 1,
            List.of(),
            selectedBudget,
            "",
            "",
            "",
            ""
        );
        FrogletRunnerCommand.BackendStatus status = FrogletRunnerCommand.backendStatus(current);
        String description = !hasCore && (vm || il)
            ? "Legacy CLI only. Native frog ignores --vm, has no instruction limit and refuses --il."
            : status.description();
        ilNotice.setText("<html><b>Backend capability:</b> " + description + "</html>");
        ilNotice.setVisible(true);
    }
}
