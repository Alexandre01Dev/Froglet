# OVH kit v2 monitoring

Run the following command as the release operator. Use an existing private directory for reports, separate from the release, data and backup directories. Set a positive reserve in KiB based on the space required for the next snapshot, an isolated restore and expected growth.

```sh
python3 monitor.py "$RELEASE" "$MONITOR_DIR/status.json" --minimum-kib "$RESERVE_KIB"
```

The check runs only the local kit report. It requires the complete inventory, rendered Compose settings, a verified daily snapshot aged zero to 26 hours and sufficient disk space. It does not read the database contents itself or start containers. Only summary fields are saved. The previous report stays in place if replacing the file fails.

Schedule it after each daily backup and alert on any nonzero exit or missing fresh report. A separate HTTPS check must cover availability and certificate renewal. Confirm notification delivery, an encrypted off-host copy and an isolated restore before invitations. Stop the scheduled check to roll it back. Leave snapshots and data in place.

Run the four offline regression tests with `python3 -B -m unittest test_monitor` from this folder.
