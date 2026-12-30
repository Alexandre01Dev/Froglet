# canon.timeline-profiler

Record main-thread calls as Chrome trace events. This package needs only a C11 compiler to build.
From the package directory on an Apple Silicon Mac, run

```sh
bash build.sh native/osx-arm64
frog profiler install . --allow-capability ffi
```

On Linux x64, change the destination to `native/linux-x64`. With a prepared kit, skip the build.
From your application directory, run

```sh
frog diagnose main.flet --profiler timeline --output build/calls
```

Open `build/calls/timeline/timeline.json` in a Chrome trace viewer.
`B` starts a call and `E` ends it. The field `args.functionId` matches `id` in `build/calls/profile.json`.
The events are streamed to disk, so traces grow with the number of calls.
To remove the subscriber, run `frog profiler remove timeline`.
