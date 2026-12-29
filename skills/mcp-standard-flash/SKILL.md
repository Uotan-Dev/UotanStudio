# MCP Standard Flash SOP

## When to use
- User requests a standard device flash workflow.

## Inputs
- Confirm the device identifier and requested operation. Set `plan.operation` to `flash`, `erase` or `reboot`. Include `plan.target` explicitly: the execution request reads it from the stored plan, not the outer preview field.
- Include the applicable `partition`, sandboxed `imagePath` or `rebootMode` in `plan`.

## Steps
Use `execute_action` with `action` and `params` for each step.

1. Call `preview_flash_plan` with `target` matching `plan.target` and the `plan` object. This stores a sandbox artifact without writing to the device. Show the device, operation, inputs, `planId` and warnings. Preview does not validate device readiness.
2. Ask user to explicitly confirm. Require `confirm=true` and `confirmationText="EXECUTE"`.
3. Only after confirmation, call `execute_flash_plan` with the same `planId` and both confirmation fields. Execution requires `AllowFlash` and a host with a device writer. Preview and confirm again if any input changes.
4. Request `get_flash_report` with `planId`. Report the recorded status, not success inferred from a preview or report lookup.

## Safety
- Default no real device write without confirmation.
- Destructive raw flash actions are blocked from direct `execute_action`; use plan actions.
- Keep raw logs in artifact refs; return summary/report.