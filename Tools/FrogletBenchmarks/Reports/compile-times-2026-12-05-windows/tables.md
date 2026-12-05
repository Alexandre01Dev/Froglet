## Load during each input

Linux: the one-minute load average before each sample. Windows: the cores the rest of the machine kept busy during each sample (16 logical cores on the reference PC).

| input | samples | load min | load median | load max |
|---|---|---|---|---|
| ecs | 45 | 2.1 | 3.0 | 4.0 |
| frog-variants | 175 | 2.8 | 6.2 | 15.2 |
| gen-large | 140 | 1.5 | 3.5 | 16.6 |
| gen-medium | 140 | 1.7 | 2.9 | 10.9 |
| gen-small | 140 | 1.4 | 2.9 | 7.0 |
| hello | 26 | 1.9 | 3.0 | 5.3 |
| kernel-calls | 60 | 0.9 | 2.3 | 5.6 |
| kernel-dispatch | 55 | 1.1 | 2.6 | 12.8 |
| kernel-ecs | 55 | 0.8 | 2.4 | 14.6 |
| kernel-map-int | 60 | 1.1 | 2.5 | 11.9 |
| kernel-map-string | 55 | 1.2 | 2.2 | 5.1 |
| kernel-objects | 55 | 1.1 | 2.2 | 4.0 |
| kernel-persistent-list | 55 | 0.8 | 2.6 | 6.1 |
| kernel-persistent-map | 55 | 1.3 | 2.7 | 5.4 |
| kernel-record-list | 55 | 1.2 | 2.7 | 5.3 |
| kernel-set-int | 55 | 1.8 | 2.7 | 4.0 |
| kernel-slot-map | 55 | 1.8 | 2.9 | 5.1 |
| kernel-sort | 60 | 2.1 | 2.8 | 5.1 |
| kernel-strings | 55 | 2.0 | 3.2 | 6.5 |
| paged_list | 45 | 0.8 | 2.4 | 3.4 |
| startup | 40 | 0.6 | 1.8 | 5.5 |

## Whole processes (wall time, then CPU time = user + system of the process and its children)

| input | language | tool / tier | scenario | wall: median (range) | CPU: median (range) | peak memory |
|---|---|---|---|---|---|---|
| ecs | froglet | cc -O0 | froglet-rt.c | 903 ms (858–947) | 867 ms (828–922) | 191 MB |
| ecs | froglet | cc -O0 | program.c | 1.05 s (1.03–1.09) | 1.05 s (1.00–1.08) | 86 MB |
| ecs | froglet | cc -O2 | froglet-rt.c | 1.20 s (1.16–1.27) | 1.16 s (1.09–1.23) | 197 MB |
| ecs | froglet | cc -O2 | program.c | 2.98 s (2.96–3.03) | 2.92 s (2.84–2.94) | 112 MB |
| ecs | froglet | inprocess | official-first | 2.53 s (1.97–2.81) | 2.61 s (2.17–3.16) | 74 MB |
| ecs | froglet | inprocess | phases-first | 2.42 s (1.97–2.67) | 2.62 s (2.08–2.78) | 74 MB |
| ecs | froglet | vm | cold | 594 ms (589–602) | 562 ms (562–594) | 54 MB |
| frog-variants | froglet | check default | empty file | 328 ms (302–409) | 312 ms (281–359) | 29 MB |
| frog-variants | froglet | check default | gen-large | 6.23 s (5.58–9.45) | 7.16 s (5.94–7.75) | 209 MB |
| frog-variants | froglet | check default | gen-medium | 1.11 s (0.99–1.66) | 1.09 s (0.95–1.47) | 97 MB |
| frog-variants | froglet | check default | gen-small | 526 ms (506–653) | 516 ms (516–609) | 43 MB |
| frog-variants | froglet | check default | paged_list | 867 ms (828–1077) | 812 ms (797–953) | 77 MB |
| frog-variants | froglet | check gen0-256MB | empty file | 324 ms (301–353) | 297 ms (250–344) | 29 MB |
| frog-variants | froglet | check gen0-256MB | gen-large | 6.39 s (5.63–9.05) | 7.53 s (6.58–8.45) | 287 MB |
| frog-variants | froglet | check gen0-256MB | gen-medium | 1.17 s (1.08–1.80) | 1.16 s (1.08–1.69) | 164 MB |
| frog-variants | froglet | check gen0-256MB | gen-small | 513 ms (507–924) | 500 ms (484–703) | 43 MB |
| frog-variants | froglet | check gen0-256MB | paged_list | 865 ms (808–972) | 812 ms (797–969) | 77 MB |
| frog-variants | froglet | check no-tiering | empty file | 553 ms (513–598) | 516 ms (500–609) | 36 MB |
| frog-variants | froglet | check no-tiering | gen-large | 6.74 s (5.85–9.49) | 6.12 s (5.70–7.28) | 210 MB |
| frog-variants | froglet | check no-tiering | gen-medium | 1.43 s (1.29–2.36) | 1.41 s (1.25–1.94) | 103 MB |
| frog-variants | froglet | check no-tiering | gen-small | 1.13 s (1.08–1.93) | 1.09 s (1.05–1.58) | 50 MB |
| frog-variants | froglet | check no-tiering | paged_list | 1.73 s (1.65–1.90) | 1.67 s (1.56–1.81) | 85 MB |
| frog-variants | froglet | check r2r | empty file | 341 ms (333–384) | 328 ms (297–359) | 74 MB |
| frog-variants | froglet | check r2r | gen-large | 5.70 s (5.33–7.03) | 7.11 s (6.53–7.86) | 254 MB |
| frog-variants | froglet | check r2r | gen-medium | 794 ms (768–879) | 781 ms (703–875) | 142 MB |
| frog-variants | froglet | check r2r | gen-small | 401 ms (386–568) | 391 ms (359–531) | 88 MB |
| frog-variants | froglet | check r2r | paged_list | 582 ms (531–821) | 516 ms (484–703) | 122 MB |
| frog-variants | froglet | check r2r-uncompressed | empty file | 160 ms (145–454) | 141 ms (141–266) | 13 MB |
| frog-variants | froglet | check r2r-uncompressed | gen-large | 5.25 s (5.05–6.62) | 6.50 s (6.06–7.84) | 193 MB |
| frog-variants | froglet | check r2r-uncompressed | gen-medium | 661 ms (622–808) | 656 ms (562–766) | 81 MB |
| frog-variants | froglet | check r2r-uncompressed | gen-small | 208 ms (196–279) | 203 ms (172–266) | 27 MB |
| frog-variants | froglet | check r2r-uncompressed | paged_list | 356 ms (334–415) | 344 ms (312–406) | 60 MB |
| frog-variants | froglet | check server-gc | empty file | 326 ms (307–377) | 328 ms (281–328) | 36 MB |
| frog-variants | froglet | check server-gc | gen-large | 5.57 s (5.22–7.70) | 7.02 s (6.53–8.05) | 232 MB |
| frog-variants | froglet | check server-gc | gen-medium | 1.18 s (1.07–1.51) | 1.14 s (1.05–1.41) | 88 MB |
| frog-variants | froglet | check server-gc | gen-small | 538 ms (526–845) | 516 ms (469–703) | 41 MB |
| frog-variants | froglet | check server-gc | paged_list | 875 ms (865–926) | 859 ms (812–891) | 55 MB |
| frog-variants | froglet | check uncompressed | empty file | 258 ms (249–367) | 234 ms (203–297) | 9 MB |
| frog-variants | froglet | check uncompressed | gen-large | 6.24 s (5.41–9.66) | 7.38 s (6.42–8.12) | 189 MB |
| frog-variants | froglet | check uncompressed | gen-medium | 999 ms (928–1243) | 969 ms (891–1203) | 77 MB |
| frog-variants | froglet | check uncompressed | gen-small | 496 ms (452–629) | 516 ms (438–578) | 23 MB |
| frog-variants | froglet | check uncompressed | paged_list | 794 ms (757–908) | 781 ms (688–859) | 57 MB |
| gen-large | c | make -O0 | cold | 4.38 s (4.34–4.89) | 29.34 s (29.08–30.33) | 21 MB |
| gen-large | c | make -O0 | incremental | 548 ms (546–601) | 625 ms (500–656) | 21 MB |
| gen-large | c | make -O2 | cold | 6.04 s (5.67–6.32) | 47.09 s (46.66–47.47) | 19 MB |
| gen-large | c | make -O2 | incremental | 541 ms (533–563) | 656 ms (500–688) | 19 MB |
| gen-large | csharp | dotnet build | cold | 5.55 s (5.39–5.59) | 24.52 s (23.36–25.59) | 538 MB |
| gen-large | csharp | dotnet build | incremental | 3.08 s (3.06–3.21) | 1.14 s (1.12–1.25) | 72 MB |
| gen-large | csharp | dotnet build | warm-server | 3.33 s (3.25–3.43) | 1.31 s (1.28–2.67) | 73 MB |
| gen-large | froglet | cc -O0 | froglet-rt.c | 978 ms (872–1092) | 938 ms (844–1047) | 191 MB |
| gen-large | froglet | cc -O0 | program.c | 122.28 s (112.46–146.03) | 118.97 s (109.17–135.14) | 3804 MB |
| gen-large | froglet | cc -O2 | froglet-rt.c | 2.60 s (1.22–5.85) | 1.61 s (1.20–2.08) | 196 MB |
| gen-large | froglet | cc -O2 | program.c | 312.73 s (287.34–460.03) | 284.34 s (273.23–376.11) | 4249 MB |
| gen-large | froglet | inprocess | official-first | 81.26 s (73.59–86.43) | 82.89 s (75.52–87.28) | 1527 MB |
| gen-large | froglet | inprocess | phases-first | 75.59 s (74.16–76.08) | 77.19 s (75.69–77.94) | 1561 MB |
| gen-large | froglet | run --il | cold | 18.40 s (17.10–19.11) | 19.92 s (18.62–20.91) | 419 MB |
| gen-large | froglet | run --native | cached | 13.14 s (12.95–14.34) | 15.27 s (14.89–16.88) | 1380 MB |
| gen-large | froglet | run --native | cold | 266.70 s (255.01–298.23) | 262.48 s (249.50–291.72) | 4250 MB |
| gen-large | froglet | run --native | incremental | 269.39 s (239.42–280.16) | 266.20 s (235.33–273.58) | 4251 MB |
| gen-large | froglet | run --vm | cold | 5.96 s (5.91–5.98) | 7.00 s (6.95–7.09) | 229 MB |
| gen-large | froglet | vm | cold | 5.60 s (5.41–6.22) | 6.69 s (6.23–7.36) | 209 MB |
| gen-large | froglet | vm | incremental | 5.42 s (5.22–5.71) | 6.48 s (6.06–6.58) | 209 MB |
| gen-large | go | go build | cold | 9.29 s (9.11–13.94) | 14.75 s (13.70–15.94) | 72 MB |
| gen-large | go | go build | incremental | 1.18 s (1.13–1.26) | 1.78 s (1.48–1.92) | 154 MB |
| gen-large | rust | cargo debug | cold | 7.94 s (7.82–9.88) | 12.48 s (11.61–12.59) | 490 MB |
| gen-large | rust | cargo debug | incremental | 2.75 s (2.67–2.79) | 2.05 s (2.00–2.19) | 435 MB |
| gen-large | rust | cargo release | cold | 16.60 s (16.42–16.83) | 128.47 s (127.00–128.77) | 592 MB |
| gen-large | rust | cargo release | incremental | 16.02 s (15.95–16.23) | 128.23 s (127.67–128.48) | 593 MB |
| gen-medium | c | make -O0 | cold | 710 ms (678–791) | 3.69 s (3.45–3.75) | 11 MB |
| gen-medium | c | make -O0 | incremental | 198 ms (196–286) | 188 ms (188–234) | 11 MB |
| gen-medium | c | make -O2 | cold | 932 ms (850–963) | 5.38 s (5.08–5.55) | 12 MB |
| gen-medium | c | make -O2 | incremental | 208 ms (195–333) | 219 ms (141–375) | 10 MB |
| gen-medium | csharp | dotnet build | cold | 3.60 s (3.58–3.67) | 6.53 s (6.34–6.73) | 122 MB |
| gen-medium | csharp | dotnet build | incremental | 1.49 s (1.47–1.51) | 1.17 s (1.16–1.20) | 72 MB |
| gen-medium | csharp | dotnet build | warm-server | 1.64 s (1.58–1.71) | 1.33 s (1.23–1.44) | 73 MB |
| gen-medium | froglet | cc -O0 | froglet-rt.c | 909 ms (852–954) | 875 ms (828–906) | 191 MB |
| gen-medium | froglet | cc -O0 | program.c | 8.74 s (8.59–8.86) | 8.62 s (8.44–8.67) | 501 MB |
| gen-medium | froglet | cc -O2 | froglet-rt.c | 1.18 s (1.16–1.22) | 1.16 s (1.09–1.19) | 197 MB |
| gen-medium | froglet | cc -O2 | program.c | 19.33 s (18.64–20.26) | 18.91 s (18.08–19.59) | 435 MB |
| gen-medium | froglet | inprocess | official-first | 14.61 s (14.22–14.65) | 17.55 s (17.16–17.66) | 231 MB |
| gen-medium | froglet | inprocess | phases-first | 13.73 s (13.56–14.01) | 16.75 s (16.25–16.88) | 237 MB |
| gen-medium | froglet | run --il | cold | 2.16 s (2.14–2.17) | 2.22 s (2.16–2.30) | 114 MB |
| gen-medium | froglet | run --native | cached | 2.41 s (2.39–2.45) | 2.47 s (2.42–2.53) | 213 MB |
| gen-medium | froglet | run --native | cold | 24.50 s (23.17–25.29) | 23.97 s (22.88–24.89) | 435 MB |
| gen-medium | froglet | run --native | incremental | 24.76 s (24.47–24.84) | 24.17 s (24.12–24.50) | 435 MB |
| gen-medium | froglet | run --vm | cold | 1.07 s (1.03–1.29) | 1.02 s (1.00–1.20) | 102 MB |
| gen-medium | froglet | vm | cold | 963 ms (960–1491) | 984 ms (969–1391) | 97 MB |
| gen-medium | froglet | vm | incremental | 979 ms (964–989) | 969 ms (938–1000) | 97 MB |
| gen-medium | go | go build | cold | 1.42 s (1.35–1.82) | 2.11 s (1.86–2.62) | 71 MB |
| gen-medium | go | go build | incremental | 732 ms (716–750) | 922 ms (859–1406) | 123 MB |
| gen-medium | rust | cargo debug | cold | 1.27 s (1.24–1.45) | 1.69 s (1.59–1.83) | 170 MB |
| gen-medium | rust | cargo debug | incremental | 719 ms (705–732) | 594 ms (422–609) | 170 MB |
| gen-medium | rust | cargo release | cold | 2.08 s (2.07–2.10) | 10.27 s (10.12–10.52) | 170 MB |
| gen-medium | rust | cargo release | incremental | 1.91 s (1.90–2.01) | 10.22 s (10.11–10.33) | 170 MB |
| gen-small | c | make -O0 | cold | 304 ms (287–324) | 688 ms (656–859) | 9 MB |
| gen-small | c | make -O0 | incremental | 158 ms (150–256) | 156 ms (141–188) | 9 MB |
| gen-small | c | make -O2 | cold | 316 ms (307–327) | 828 ms (750–953) | 10 MB |
| gen-small | c | make -O2 | incremental | 154 ms (150–290) | 125 ms (109–250) | 9 MB |
| gen-small | csharp | dotnet build | cold | 3.27 s (3.25–3.44) | 4.23 s (3.98–4.42) | 73 MB |
| gen-small | csharp | dotnet build | incremental | 1.26 s (1.23–1.27) | 1.20 s (1.14–1.25) | 72 MB |
| gen-small | csharp | dotnet build | warm-server | 1.42 s (1.39–3.32) | 1.27 s (1.25–4.05) | 73 MB |
| gen-small | froglet | cc -O0 | froglet-rt.c | 879 ms (865–914) | 867 ms (781–922) | 191 MB |
| gen-small | froglet | cc -O0 | program.c | 1.18 s (1.16–1.20) | 1.14 s (1.12–1.20) | 94 MB |
| gen-small | froglet | cc -O2 | froglet-rt.c | 1.21 s (1.19–1.47) | 1.18 s (1.11–1.39) | 197 MB |
| gen-small | froglet | cc -O2 | program.c | 2.13 s (2.05–2.20) | 2.09 s (1.94–2.14) | 112 MB |
| gen-small | froglet | inprocess | official-first | 3.20 s (2.92–3.27) | 3.52 s (3.14–3.69) | 75 MB |
| gen-small | froglet | inprocess | phases-first | 2.96 s (2.87–3.22) | 3.31 s (3.06–3.64) | 75 MB |
| gen-small | froglet | run --il | cold | 717 ms (696–727) | 703 ms (672–719) | 56 MB |
| gen-small | froglet | run --native | cached | 827 ms (793–838) | 828 ms (812–859) | 94 MB |
| gen-small | froglet | run --native | cold | 4.21 s (4.17–4.26) | 4.08 s (3.89–4.19) | 197 MB |
| gen-small | froglet | run --native | incremental | 4.24 s (4.19–4.28) | 4.12 s (3.98–4.20) | 197 MB |
| gen-small | froglet | run --vm | cold | 530 ms (506–542) | 516 ms (500–531) | 43 MB |
| gen-small | froglet | vm | cold | 475 ms (464–493) | 453 ms (438–500) | 43 MB |
| gen-small | froglet | vm | incremental | 500 ms (484–509) | 469 ms (438–500) | 43 MB |
| gen-small | go | go build | cold | 484 ms (475–892) | 828 ms (750–1094) | 66 MB |
| gen-small | go | go build | incremental | 681 ms (679–747) | 1.02 s (0.84–1.14) | 121 MB |
| gen-small | rust | cargo debug | cold | 580 ms (556–1195) | 703 ms (594–1203) | 169 MB |
| gen-small | rust | cargo debug | incremental | 523 ms (466–559) | 391 ms (250–578) | 181 MB |
| gen-small | rust | cargo release | cold | 728 ms (702–789) | 781 ms (688–828) | 168 MB |
| gen-small | rust | cargo release | incremental | 568 ms (565–569) | 547 ms (516–562) | 168 MB |
| hello | froglet | inprocess | official-first | 539 ms (525–567) | 547 ms (531–562) | 38 MB |
| hello | froglet | inprocess | phases-first | 543 ms (530–553) | 516 ms (469–547) | 38 MB |
| hello | froglet | run --il | cold | 487 ms (472–506) | 469 ms (438–484) | 32 MB |
| hello | froglet | run --vm | cold | 425 ms (412–435) | 422 ms (391–422) | 30 MB |
| hello | froglet | vm | cold | 403 ms (390–423) | 391 ms (375–453) | 30 MB |
| kernel-calls | c | cc -O0 | cold | 369 ms (361–373) | 344 ms (312–359) | 27 MB |
| kernel-calls | c | cc -O2 | cold | 156 ms (149–156) | 156 ms (141–203) | 15 MB |
| kernel-calls | froglet | cc -O0 | froglet-rt.c | 901 ms (854–1900) | 883 ms (797–953) | 191 MB |
| kernel-calls | froglet | cc -O0 | program.c | 396 ms (394–497) | 359 ms (344–375) | 28 MB |
| kernel-calls | froglet | cc -O2 | froglet-rt.c | 1.20 s (1.15–1.29) | 1.17 s (1.09–1.25) | 197 MB |
| kernel-calls | froglet | cc -O2 | program.c | 261 ms (257–263) | 234 ms (219–266) | 19 MB |
| kernel-calls | froglet | inprocess | official-first | 484 ms (482–501) | 484 ms (469–500) | 37 MB |
| kernel-calls | froglet | inprocess | phases-first | 490 ms (476–491) | 484 ms (469–500) | 37 MB |
| kernel-calls | froglet | vm | cold | 360 ms (355–360) | 359 ms (359–375) | 30 MB |
| kernel-calls | go | go build | cold | 871 ms (830–1532) | 906 ms (703–1422) | 119 MB |
| kernel-dispatch | c | cc -O0 | cold | 390 ms (383–771) | 375 ms (359–469) | 27 MB |
| kernel-dispatch | c | cc -O2 | cold | 184 ms (171–206) | 156 ms (141–188) | 16 MB |
| kernel-dispatch | froglet | cc -O0 | froglet-rt.c | 896 ms (860–951) | 844 ms (828–922) | 191 MB |
| kernel-dispatch | froglet | cc -O0 | program.c | 437 ms (430–448) | 422 ms (406–438) | 32 MB |
| kernel-dispatch | froglet | cc -O2 | froglet-rt.c | 1.23 s (1.17–1.28) | 1.20 s (1.12–1.27) | 197 MB |
| kernel-dispatch | froglet | cc -O2 | program.c | 335 ms (324–344) | 312 ms (281–344) | 24 MB |
| kernel-dispatch | froglet | inprocess | official-first | 646 ms (625–662) | 625 ms (594–641) | 61 MB |
| kernel-dispatch | froglet | inprocess | phases-first | 635 ms (618–641) | 641 ms (609–641) | 61 MB |
| kernel-dispatch | froglet | vm | cold | 428 ms (421–538) | 406 ms (391–469) | 30 MB |
| kernel-ecs | c | cc -O0 | cold | 384 ms (375–410) | 359 ms (344–422) | 28 MB |
| kernel-ecs | c | cc -O2 | cold | 259 ms (251–270) | 250 ms (234–281) | 18 MB |
| kernel-ecs | froglet | cc -O0 | froglet-rt.c | 892 ms (861–2164) | 906 ms (828–1328) | 191 MB |
| kernel-ecs | froglet | cc -O0 | program.c | 973 ms (936–988) | 859 ms (828–969) | 76 MB |
| kernel-ecs | froglet | cc -O2 | froglet-rt.c | 1.28 s (1.16–2.96) | 1.20 s (1.12–1.88) | 197 MB |
| kernel-ecs | froglet | cc -O2 | program.c | 2.73 s (2.38–3.95) | 2.59 s (2.36–3.09) | 93 MB |
| kernel-ecs | froglet | inprocess | official-first | 2.04 s (1.98–2.07) | 2.11 s (2.05–2.17) | 71 MB |
| kernel-ecs | froglet | inprocess | phases-first | 1.96 s (1.94–2.06) | 2.06 s (2.03–2.25) | 72 MB |
| kernel-ecs | froglet | vm | cold | 451 ms (442–460) | 453 ms (422–469) | 38 MB |
| kernel-map-int | c | cc -O0 | cold | 368 ms (365–379) | 344 ms (328–391) | 27 MB |
| kernel-map-int | c | cc -O2 | cold | 178 ms (175–188) | 172 ms (156–172) | 16 MB |
| kernel-map-int | froglet | cc -O0 | froglet-rt.c | 916 ms (858–1346) | 914 ms (828–1250) | 191 MB |
| kernel-map-int | froglet | cc -O0 | program.c | 439 ms (426–542) | 438 ms (391–469) | 30 MB |
| kernel-map-int | froglet | cc -O2 | froglet-rt.c | 1.20 s (1.17–1.30) | 1.15 s (1.09–1.20) | 197 MB |
| kernel-map-int | froglet | cc -O2 | program.c | 383 ms (366–410) | 375 ms (344–391) | 26 MB |
| kernel-map-int | froglet | inprocess | official-first | 579 ms (552–616) | 578 ms (531–609) | 53 MB |
| kernel-map-int | froglet | inprocess | phases-first | 556 ms (541–564) | 531 ms (500–547) | 52 MB |
| kernel-map-int | froglet | vm | cold | 378 ms (375–378) | 375 ms (359–391) | 30 MB |
| kernel-map-int | go | go build | cold | 822 ms (814–834) | 828 ms (703–1047) | 119 MB |
| kernel-map-string | c | cc -O0 | cold | 377 ms (367–401) | 344 ms (328–406) | 27 MB |
| kernel-map-string | c | cc -O2 | cold | 182 ms (175–186) | 172 ms (125–234) | 16 MB |
| kernel-map-string | froglet | cc -O0 | froglet-rt.c | 898 ms (869–948) | 891 ms (844–906) | 191 MB |
| kernel-map-string | froglet | cc -O0 | program.c | 448 ms (445–474) | 406 ms (391–438) | 34 MB |
| kernel-map-string | froglet | cc -O2 | froglet-rt.c | 1.20 s (1.16–1.28) | 1.18 s (1.14–1.23) | 197 MB |
| kernel-map-string | froglet | cc -O2 | program.c | 551 ms (539–556) | 500 ms (484–547) | 34 MB |
| kernel-map-string | froglet | inprocess | official-first | 576 ms (568–581) | 547 ms (531–562) | 54 MB |
| kernel-map-string | froglet | inprocess | phases-first | 572 ms (559–592) | 547 ms (516–594) | 54 MB |
| kernel-map-string | froglet | vm | cold | 388 ms (379–397) | 375 ms (344–391) | 30 MB |
| kernel-objects | c | cc -O0 | cold | 365 ms (362–367) | 344 ms (328–375) | 27 MB |
| kernel-objects | c | cc -O2 | cold | 156 ms (153–163) | 125 ms (94–156) | 15 MB |
| kernel-objects | froglet | cc -O0 | froglet-rt.c | 910 ms (880–948) | 859 ms (828–922) | 191 MB |
| kernel-objects | froglet | cc -O0 | program.c | 401 ms (396–410) | 375 ms (375–438) | 30 MB |
| kernel-objects | froglet | cc -O2 | froglet-rt.c | 1.21 s (1.15–1.24) | 1.17 s (1.14–1.22) | 197 MB |
| kernel-objects | froglet | cc -O2 | program.c | 287 ms (280–289) | 266 ms (250–297) | 20 MB |
| kernel-objects | froglet | inprocess | official-first | 563 ms (554–574) | 547 ms (531–562) | 46 MB |
| kernel-objects | froglet | inprocess | phases-first | 562 ms (547–569) | 547 ms (516–578) | 46 MB |
| kernel-objects | froglet | vm | cold | 384 ms (380–389) | 375 ms (359–391) | 30 MB |
| kernel-persistent-list | c | cc -O0 | cold | 390 ms (369–433) | 375 ms (312–391) | 28 MB |
| kernel-persistent-list | c | cc -O2 | cold | 196 ms (192–204) | 188 ms (172–203) | 17 MB |
| kernel-persistent-list | froglet | cc -O0 | froglet-rt.c | 889 ms (867–946) | 867 ms (797–922) | 191 MB |
| kernel-persistent-list | froglet | cc -O0 | program.c | 422 ms (414–441) | 391 ms (359–406) | 31 MB |
| kernel-persistent-list | froglet | cc -O2 | froglet-rt.c | 1.21 s (1.16–1.22) | 1.16 s (1.12–1.19) | 197 MB |
| kernel-persistent-list | froglet | cc -O2 | program.c | 393 ms (383–403) | 375 ms (359–391) | 26 MB |
| kernel-persistent-list | froglet | inprocess | official-first | 543 ms (529–572) | 531 ms (516–547) | 48 MB |
| kernel-persistent-list | froglet | inprocess | phases-first | 550 ms (539–555) | 531 ms (516–547) | 48 MB |
| kernel-persistent-list | froglet | vm | cold | 381 ms (375–398) | 375 ms (359–391) | 30 MB |
| kernel-persistent-map | c | cc -O0 | cold | 382 ms (371–393) | 359 ms (344–391) | 28 MB |
| kernel-persistent-map | c | cc -O2 | cold | 270 ms (259–288) | 266 ms (234–281) | 19 MB |
| kernel-persistent-map | froglet | cc -O0 | froglet-rt.c | 911 ms (896–925) | 875 ms (797–906) | 191 MB |
| kernel-persistent-map | froglet | cc -O0 | program.c | 426 ms (418–439) | 406 ms (375–438) | 34 MB |
| kernel-persistent-map | froglet | cc -O2 | froglet-rt.c | 1.22 s (1.17–1.26) | 1.17 s (1.14–1.22) | 197 MB |
| kernel-persistent-map | froglet | cc -O2 | program.c | 445 ms (438–445) | 391 ms (375–406) | 27 MB |
| kernel-persistent-map | froglet | inprocess | official-first | 574 ms (560–582) | 562 ms (531–562) | 54 MB |
| kernel-persistent-map | froglet | inprocess | phases-first | 579 ms (568–589) | 562 ms (547–578) | 54 MB |
| kernel-persistent-map | froglet | vm | cold | 384 ms (381–387) | 359 ms (344–391) | 30 MB |
| kernel-record-list | c | cc -O0 | cold | 374 ms (368–405) | 344 ms (344–375) | 27 MB |
| kernel-record-list | c | cc -O2 | cold | 179 ms (169–188) | 172 ms (156–188) | 16 MB |
| kernel-record-list | froglet | cc -O0 | froglet-rt.c | 902 ms (878–932) | 852 ms (797–906) | 191 MB |
| kernel-record-list | froglet | cc -O0 | program.c | 405 ms (398–417) | 391 ms (359–422) | 30 MB |
| kernel-record-list | froglet | cc -O2 | froglet-rt.c | 1.21 s (1.17–1.25) | 1.16 s (1.14–1.23) | 196 MB |
| kernel-record-list | froglet | cc -O2 | program.c | 273 ms (265–284) | 250 ms (219–297) | 21 MB |
| kernel-record-list | froglet | inprocess | official-first | 669 ms (655–745) | 656 ms (641–734) | 61 MB |
| kernel-record-list | froglet | inprocess | phases-first | 649 ms (636–660) | 641 ms (641–656) | 62 MB |
| kernel-record-list | froglet | vm | cold | 397 ms (382–415) | 375 ms (359–391) | 30 MB |
| kernel-set-int | c | cc -O0 | cold | 376 ms (369–385) | 359 ms (344–375) | 28 MB |
| kernel-set-int | c | cc -O2 | cold | 202 ms (196–212) | 188 ms (172–203) | 17 MB |
| kernel-set-int | froglet | cc -O0 | froglet-rt.c | 906 ms (877–937) | 875 ms (844–906) | 191 MB |
| kernel-set-int | froglet | cc -O0 | program.c | 442 ms (432–453) | 422 ms (391–453) | 31 MB |
| kernel-set-int | froglet | cc -O2 | froglet-rt.c | 1.22 s (1.20–1.24) | 1.16 s (1.11–1.23) | 197 MB |
| kernel-set-int | froglet | cc -O2 | program.c | 421 ms (412–426) | 391 ms (375–422) | 28 MB |
| kernel-set-int | froglet | inprocess | official-first | 582 ms (569–584) | 578 ms (547–594) | 54 MB |
| kernel-set-int | froglet | inprocess | phases-first | 586 ms (571–600) | 578 ms (547–609) | 54 MB |
| kernel-set-int | froglet | vm | cold | 388 ms (384–400) | 391 ms (359–406) | 30 MB |
| kernel-slot-map | c | cc -O0 | cold | 382 ms (370–397) | 359 ms (344–375) | 28 MB |
| kernel-slot-map | c | cc -O2 | cold | 192 ms (187–204) | 188 ms (172–219) | 17 MB |
| kernel-slot-map | froglet | cc -O0 | froglet-rt.c | 943 ms (900–1083) | 922 ms (875–1016) | 191 MB |
| kernel-slot-map | froglet | cc -O0 | program.c | 418 ms (412–422) | 422 ms (391–422) | 31 MB |
| kernel-slot-map | froglet | cc -O2 | froglet-rt.c | 1.25 s (1.20–1.32) | 1.18 s (1.11–1.23) | 197 MB |
| kernel-slot-map | froglet | cc -O2 | program.c | 344 ms (329–354) | 328 ms (312–344) | 24 MB |
| kernel-slot-map | froglet | inprocess | official-first | 624 ms (610–638) | 625 ms (531–641) | 60 MB |
| kernel-slot-map | froglet | inprocess | phases-first | 604 ms (602–626) | 594 ms (578–625) | 61 MB |
| kernel-slot-map | froglet | vm | cold | 412 ms (398–462) | 406 ms (391–422) | 30 MB |
| kernel-sort | c | cc -O0 | cold | 371 ms (360–387) | 328 ms (312–359) | 27 MB |
| kernel-sort | c | cc -O2 | cold | 171 ms (169–176) | 156 ms (141–172) | 16 MB |
| kernel-sort | froglet | cc -O0 | froglet-rt.c | 912 ms (883–936) | 867 ms (828–922) | 191 MB |
| kernel-sort | froglet | cc -O0 | program.c | 413 ms (411–418) | 391 ms (391–438) | 30 MB |
| kernel-sort | froglet | cc -O2 | froglet-rt.c | 1.21 s (1.19–1.23) | 1.16 s (1.12–1.22) | 197 MB |
| kernel-sort | froglet | cc -O2 | program.c | 322 ms (312–327) | 312 ms (250–312) | 22 MB |
| kernel-sort | froglet | inprocess | official-first | 656 ms (631–706) | 609 ms (594–641) | 61 MB |
| kernel-sort | froglet | inprocess | phases-first | 635 ms (623–652) | 625 ms (594–656) | 61 MB |
| kernel-sort | froglet | vm | cold | 391 ms (387–404) | 391 ms (375–406) | 30 MB |
| kernel-sort | go | go build | cold | 832 ms (812–849) | 828 ms (656–1062) | 119 MB |
| kernel-strings | c | cc -O0 | cold | 392 ms (380–401) | 359 ms (328–375) | 27 MB |
| kernel-strings | c | cc -O2 | cold | 177 ms (164–185) | 156 ms (141–172) | 15 MB |
| kernel-strings | froglet | cc -O0 | froglet-rt.c | 886 ms (860–931) | 836 ms (797–891) | 191 MB |
| kernel-strings | froglet | cc -O0 | program.c | 446 ms (434–466) | 422 ms (406–438) | 32 MB |
| kernel-strings | froglet | cc -O2 | froglet-rt.c | 1.19 s (1.17–1.26) | 1.18 s (1.14–1.22) | 197 MB |
| kernel-strings | froglet | cc -O2 | program.c | 515 ms (512–521) | 484 ms (469–516) | 32 MB |
| kernel-strings | froglet | inprocess | official-first | 542 ms (509–558) | 516 ms (500–531) | 41 MB |
| kernel-strings | froglet | inprocess | phases-first | 534 ms (518–554) | 531 ms (516–562) | 41 MB |
| kernel-strings | froglet | vm | cold | 387 ms (380–405) | 391 ms (359–422) | 30 MB |
| paged_list | froglet | cc -O0 | froglet-rt.c | 894 ms (869–935) | 852 ms (828–891) | 191 MB |
| paged_list | froglet | cc -O0 | program.c | 362 ms (357–373) | 344 ms (328–359) | 27 MB |
| paged_list | froglet | cc -O2 | froglet-rt.c | 1.21 s (1.17–1.26) | 1.18 s (1.09–1.25) | 197 MB |
| paged_list | froglet | cc -O2 | program.c | 218 ms (209–224) | 203 ms (188–219) | 17 MB |
| paged_list | froglet | inprocess | official-first | 5.17 s (4.82–5.51) | 6.41 s (5.72–6.88) | 85 MB |
| paged_list | froglet | inprocess | phases-first | 5.20 s (4.84–5.76) | 6.06 s (5.84–7.31) | 85 MB |
| paged_list | froglet | vm | cold | 787 ms (776–798) | 734 ms (703–781) | 77 MB |
| startup | csharp | dotnet | --version | 140 ms (139–150) | 125 ms (109–141) | 10 MB |
| startup | froglet | bench | empty file | 318 ms (316–324) | 312 ms (297–328) | 14 MB |
| startup | froglet | frog --version | startup | 134 ms (129–142) | 125 ms (109–141) | 23 MB |
| startup | froglet | frog check | empty file | 280 ms (272–295) | 281 ms (266–281) | 29 MB |
| startup | froglet | frog-r2r --version | startup | 265 ms (264–301) | 266 ms (250–266) | 73 MB |
| startup | froglet | frog-r2r check | empty file | 300 ms (296–312) | 297 ms (281–312) | 74 MB |
| startup | go | go | version | 54 ms (51–75) | 31 ms (31–47) | 46 MB |
| startup | rust | rustc | --version | 54 ms (53–79) | 47 ms (31–78) | 3 MB |

Peak memory: RSS of the largest process on Linux; on Windows the largest peak committed private memory of one process of the tree (a different measure, not comparable with the Linux figures).

Failed samples (left out): hello/froglet/run --native/cold ×1

## Froglet in one process: phases (ms)

### ecs

functions 40; instructions 1757; cLines 3810; breakdown skipped: the project has package references; the replica covers projects without

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–1.1) | 1.1 ms (0.6–2.8) |
| whole compile (VM tier) | 331 ms (319–337) | 73 ms (25–134) |
| parse entry | 20 ms (18–22) | 0.8 ms (0.6–1.5) |
| IL tier (lowering + IL emit) | 127 ms (122–140) | 26 ms (19–75) |
| C backend (lowering + C emit) | 202 ms (193–214) | 70 ms (52–132) |

### gen-large

modules 201; functions 5401; instructions 399407; cLines 715635

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 1.0 ms (0.9–1.1) | 0.5 ms (0.4–0.9) |
| whole compile (VM tier) | 5.28 s (4.88–6.24) | 2.90 s (2.57–3.65) |
| parse entry | 15 ms (15–19) | 0.4 ms (0.3–0.6) |
| manifest+setup | 26 ms (25–31) | 0.4 ms (0.4–0.7) |
| lower entry | 3.5 ms (3.2–12.5) | 0.0 ms (0.0–0.1) |
| read+parse imports | 1.10 s (1.04–1.18) | 510 ms (395–652) |
| type-check + emit bytecode | 3.80 s (3.71–3.90) | 2.40 s (2.14–2.99) |
| analyzers | 1.7 ms (1.6–2.5) | 0.0 ms (0.0–0.1) |
| IL tier (lowering + IL emit) | 3.67 s (3.52–3.97) | 1.98 s (1.65–2.59) |
| C backend (lowering + C emit) | 8.10 s (7.35–8.26) | 6.14 s (5.62–7.81) |

### gen-medium

modules 26; functions 551; instructions 40057; cLines 71985

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.8 ms (0.8–0.9) | 0.4 ms (0.4–1.1) |
| whole compile (VM tier) | 723 ms (702–1014) | 165 ms (139–244) |
| parse entry | 12 ms (12–18) | 0.1 ms (0.1–0.4) |
| manifest+setup | 26 ms (25–28) | 0.4 ms (0.3–0.9) |
| lower entry | 3.4 ms (3.0–11.7) | 0.0 ms (0.0–0.0) |
| read+parse imports | 136 ms (125–143) | 38 ms (30–98) |
| type-check + emit bytecode | 508 ms (502–533) | 124 ms (99–167) |
| analyzers | 1.4 ms (1.3–1.4) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 337 ms (318–349) | 112 ms (85–251) |
| C backend (lowering + C emit) | 1.36 s (1.32–1.41) | 571 ms (499–914) |

### gen-small

modules 6; functions 61; instructions 4067; cLines 7425

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 1.0 ms (0.9–1.0) | 1.0 ms (0.6–2.6) |
| whole compile (VM tier) | 254 ms (241–289) | 55 ms (47–101) |
| parse entry | 12 ms (12–13) | 0.1 ms (0.1–0.2) |
| manifest+setup | 26 ms (25–27) | 0.4 ms (0.3–0.7) |
| lower entry | 4.0 ms (3.2–11.4) | 0.0 ms (0.0–0.0) |
| read+parse imports | 51 ms (44–62) | 12 ms (10–101) |
| type-check + emit bytecode | 139 ms (135–147) | 43 ms (34–93) |
| analyzers | 1.4 ms (1.3–1.5) | 0.0 ms (0.0–0.1) |
| IL tier (lowering + IL emit) | 95 ms (94–103) | 25 ms (21–92) |
| C backend (lowering + C emit) | 185 ms (177–194) | 101 ms (86–126) |

### hello

modules 1; functions 1; instructions 81; cOk=false: FLETC1511: The C backend does not emit a ref to a global passed as a value or to a function yet.

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 1.1 ms (1.0–1.1) | 0.8 ms (0.7–1.3) |
| whole compile (VM tier) | 158 ms (153–163) | 0.8 ms (0.7–1.1) |
| parse entry | 13 ms (13–14) | 0.1 ms (0.1–0.2) |
| manifest+setup | 20 ms (19–20) | 0.3 ms (0.3–0.5) |
| lower entry | 3.3 ms (3.3–12.6) | 0.0 ms (0.0–0.1) |
| read+parse imports | 9.2 ms (8.6–9.5) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 82 ms (79–90) | 0.3 ms (0.3–0.5) |
| analyzers | 1.4 ms (1.3–1.5) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 74 ms (69–80) | 1.7 ms (1.5–2.6) |
| C backend (lowering + C emit) | 81 ms (79–89) | 2.4 ms (2.0–6.2) |

### kernel-calls

modules 1; functions 2; instructions 54; cLines 159

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–1.0) | 0.8 ms (0.7–1.0) |
| whole compile (VM tier) | 128 ms (127–148) | 0.9 ms (0.8–1.4) |
| parse entry | 12 ms (12–13) | 0.1 ms (0.1–0.2) |
| manifest+setup | 8.8 ms (8.6–9.8) | 0.2 ms (0.1–0.4) |
| lower entry | 3.2 ms (3.1–12.4) | 0.0 ms (0.0–0.1) |
| read+parse imports | 8.5 ms (8.4–8.5) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 80 ms (80–87) | 0.5 ms (0.5–1.1) |
| analyzers | 1.4 ms (1.2–1.5) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 63 ms (55–69) | 1.3 ms (1.2–1.7) |
| C backend (lowering + C emit) | 80 ms (80–87) | 1.9 ms (1.8–2.9) |

### kernel-dispatch

modules 1; functions 5; instructions 133; cLines 336

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–0.9) | 0.8 ms (0.7–1.4) |
| whole compile (VM tier) | 173 ms (167–184) | 1.8 ms (1.7–3.5) |
| parse entry | 15 ms (13–15) | 0.2 ms (0.1–1.7) |
| manifest+setup | 9.8 ms (8.7–9.9) | 0.2 ms (0.2–0.4) |
| lower entry | 12 ms (3–13) | 0.0 ms (0.0–0.1) |
| read+parse imports | 9.4 ms (8.4–9.8) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 112 ms (111–125) | 1.4 ms (1.3–5.0) |
| analyzers | 1.3 ms (1.2–1.4) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 83 ms (77–85) | 2.4 ms (2.3–3.3) |
| C backend (lowering + C emit) | 106 ms (104–110) | 5.1 ms (3.8–8.4) |

### kernel-ecs

modules 1; functions 37; instructions 1656; cLines 3354

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–1.2) | 0.8 ms (0.6–1.7) |
| whole compile (VM tier) | 213 ms (205–255) | 26 ms (22–37) |
| parse entry | 19 ms (18–21) | 1.6 ms (1.5–2.2) |
| manifest+setup | 8.7 ms (8.6–9.8) | 0.2 ms (0.2–0.3) |
| lower entry | 11 ms (11–12) | 0.1 ms (0.0–0.2) |
| read+parse imports | 8.6 ms (8.4–8.8) | 0.0 ms (0.0–0.3) |
| type-check + emit bytecode | 146 ms (144–153) | 24 ms (20–41) |
| analyzers | 1.3 ms (1.3–1.6) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 108 ms (103–114) | 21 ms (16–29) |
| C backend (lowering + C emit) | 193 ms (191–213) | 69 ms (47–99) |

### kernel-map-int

modules 1; functions 1; instructions 90; cLines 228

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–1.0) | 0.8 ms (0.7–1.1) |
| whole compile (VM tier) | 164 ms (150–172) | 1.2 ms (1.1–1.7) |
| parse entry | 14 ms (13–15) | 0.1 ms (0.1–0.2) |
| manifest+setup | 9.8 ms (8.8–11.1) | 0.2 ms (0.1–0.3) |
| lower entry | 3.8 ms (3.2–11.8) | 0.0 ms (0.0–0.0) |
| read+parse imports | 8.6 ms (8.3–9.3) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 96 ms (95–99) | 0.8 ms (0.7–1.2) |
| analyzers | 1.3 ms (1.2–1.4) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 66 ms (65–73) | 1.8 ms (1.7–2.1) |
| C backend (lowering + C emit) | 93 ms (89–96) | 4.0 ms (3.5–7.9) |

### kernel-map-string

modules 1; functions 1; instructions 96; cLines 245

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–1.0) | 0.8 ms (0.7–1.1) |
| whole compile (VM tier) | 152 ms (150–168) | 1.3 ms (1.2–1.7) |
| parse entry | 13 ms (13–14) | 0.1 ms (0.1–0.2) |
| manifest+setup | 9.0 ms (8.7–9.7) | 0.2 ms (0.1–0.3) |
| lower entry | 11 ms (3–12) | 0.0 ms (0.0–0.0) |
| read+parse imports | 9.3 ms (8.4–11.1) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 100 ms (97–106) | 0.9 ms (0.8–1.3) |
| analyzers | 1.3 ms (1.3–1.5) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 70 ms (65–77) | 1.9 ms (1.8–2.8) |
| C backend (lowering + C emit) | 95 ms (91–100) | 4.2 ms (3.7–10.2) |

### kernel-objects

modules 1; functions 3; instructions 75; cLines 228

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–1.0) | 0.8 ms (0.7–1.2) |
| whole compile (VM tier) | 160 ms (152–168) | 1.3 ms (1.2–1.6) |
| parse entry | 12 ms (12–14) | 0.1 ms (0.1–0.2) |
| manifest+setup | 9.2 ms (8.9–9.6) | 0.2 ms (0.1–0.4) |
| lower entry | 3.2 ms (3.2–11.5) | 0.0 ms (0.0–0.0) |
| read+parse imports | 8.6 ms (8.4–8.7) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 103 ms (102–107) | 0.9 ms (0.8–1.4) |
| analyzers | 1.3 ms (1.3–1.4) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 72 ms (69–77) | 1.8 ms (1.7–2.2) |
| C backend (lowering + C emit) | 94 ms (93–101) | 2.8 ms (2.6–3.6) |

### kernel-persistent-list

modules 1; functions 1; instructions 86; cLines 220

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–0.9) | 0.8 ms (0.7–1.2) |
| whole compile (VM tier) | 151 ms (149–159) | 1.3 ms (1.2–2.8) |
| parse entry | 14 ms (12–14) | 0.1 ms (0.1–1.4) |
| manifest+setup | 9.0 ms (8.6–9.7) | 0.2 ms (0.1–0.3) |
| lower entry | 3.7 ms (3.2–11.2) | 0.0 ms (0.0–0.0) |
| read+parse imports | 8.7 ms (8.3–9.2) | 0.0 ms (0.0–0.0) |
| type-check + emit bytecode | 99 ms (93–100) | 0.9 ms (0.9–1.5) |
| analyzers | 1.3 ms (1.2–1.3) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 66 ms (62–76) | 1.6 ms (1.5–2.3) |
| C backend (lowering + C emit) | 89 ms (86–98) | 3.1 ms (2.8–6.7) |

### kernel-persistent-map

modules 1; functions 1; instructions 105; cLines 240

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–1.6) | 0.8 ms (0.7–1.2) |
| whole compile (VM tier) | 154 ms (144–155) | 1.7 ms (1.6–3.5) |
| parse entry | 13 ms (12–14) | 0.1 ms (0.1–1.2) |
| manifest+setup | 9.0 ms (8.8–9.3) | 0.2 ms (0.2–0.3) |
| lower entry | 11 ms (3–12) | 0.0 ms (0.0–0.0) |
| read+parse imports | 8.5 ms (8.4–8.8) | 0.0 ms (0.0–0.0) |
| type-check + emit bytecode | 99 ms (94–109) | 1.3 ms (1.2–2.0) |
| analyzers | 1.3 ms (1.2–1.7) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 67 ms (63–74) | 1.7 ms (1.6–2.7) |
| C backend (lowering + C emit) | 94 ms (92–99) | 3.8 ms (3.5–7.9) |

### kernel-record-list

modules 1; functions 1; instructions 122; cLines 277

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 1.0 ms (0.9–1.0) | 0.8 ms (0.6–1.2) |
| whole compile (VM tier) | 174 ms (146–178) | 1.4 ms (1.2–2.5) |
| parse entry | 13 ms (13–14) | 0.1 ms (0.1–0.2) |
| manifest+setup | 9.6 ms (8.7–9.9) | 0.2 ms (0.1–0.3) |
| lower entry | 11 ms (3–13) | 0.0 ms (0.0–0.1) |
| read+parse imports | 8.5 ms (8.3–9.2) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 102 ms (99–108) | 0.9 ms (0.8–1.2) |
| analyzers | 1.3 ms (1.2–1.4) | 0.0 ms (0.0–0.1) |
| IL tier (lowering + IL emit) | 82 ms (76–87) | 4.1 ms (3.5–9.1) |
| C backend (lowering + C emit) | 105 ms (103–121) | 8.4 ms (6.7–17.8) |

### kernel-set-int

modules 1; functions 1; instructions 100; cLines 223

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 1.0 ms (0.9–1.0) | 0.8 ms (0.7–1.3) |
| whole compile (VM tier) | 159 ms (149–174) | 1.3 ms (1.2–2.0) |
| parse entry | 14 ms (13–15) | 0.1 ms (0.1–0.3) |
| manifest+setup | 9.9 ms (9.0–10.8) | 0.2 ms (0.2–0.3) |
| lower entry | 11 ms (3–15) | 0.0 ms (0.0–0.0) |
| read+parse imports | 8.9 ms (8.4–9.3) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 101 ms (99–103) | 0.9 ms (0.8–1.5) |
| analyzers | 1.3 ms (1.2–1.5) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 67 ms (64–79) | 1.8 ms (1.7–3.0) |
| C backend (lowering + C emit) | 94 ms (90–102) | 4.1 ms (3.7–11.0) |

### kernel-slot-map

modules 1; functions 1; instructions 111; cLines 257

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 0.9 ms (0.9–1.1) | 0.8 ms (0.7–1.3) |
| whole compile (VM tier) | 164 ms (152–173) | 1.6 ms (1.5–4.4) |
| parse entry | 13 ms (13–17) | 0.1 ms (0.1–0.9) |
| manifest+setup | 9.3 ms (8.9–12.0) | 0.2 ms (0.2–0.6) |
| lower entry | 11 ms (3–13) | 0.0 ms (0.0–0.0) |
| read+parse imports | 8.8 ms (8.6–9.9) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 103 ms (100–109) | 1.2 ms (1.0–1.9) |
| analyzers | 1.3 ms (1.2–1.4) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 76 ms (69–84) | 2.3 ms (2.1–6.8) |
| C backend (lowering + C emit) | 104 ms (97–108) | 5.0 ms (3.8–6.7) |

### kernel-sort

modules 1; functions 3; instructions 174; cLines 417

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 1.2 ms (1.0–1.2) | 0.8 ms (0.6–1.5) |
| whole compile (VM tier) | 154 ms (149–174) | 2.3 ms (1.9–4.8) |
| parse entry | 13 ms (13–13) | 0.2 ms (0.2–1.1) |
| manifest+setup | 8.9 ms (8.8–9.2) | 0.2 ms (0.2–0.4) |
| lower entry | 11 ms (3–12) | 0.0 ms (0.0–0.1) |
| read+parse imports | 9.1 ms (8.6–9.3) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 102 ms (98–106) | 1.8 ms (1.4–4.6) |
| analyzers | 1.3 ms (1.3–1.4) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 78 ms (73–81) | 2.1 ms (1.7–3.3) |
| C backend (lowering + C emit) | 112 ms (106–117) | 6.3 ms (4.7–14.7) |

### kernel-strings

modules 1; functions 1; instructions 59; cLines 153

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 1.0 ms (1.0–1.1) | 0.8 ms (0.7–1.4) |
| whole compile (VM tier) | 156 ms (140–166) | 0.9 ms (0.8–1.5) |
| parse entry | 14 ms (13–16) | 0.1 ms (0.1–0.2) |
| manifest+setup | 9.0 ms (8.7–10.0) | 0.2 ms (0.1–0.3) |
| lower entry | 3.7 ms (3.2–12.3) | 0.0 ms (0.0–0.0) |
| read+parse imports | 9.0 ms (8.4–9.9) | 0.0 ms (0.0–0.1) |
| type-check + emit bytecode | 100 ms (92–103) | 0.6 ms (0.5–0.9) |
| analyzers | 1.3 ms (1.2–1.8) | 0.0 ms (0.0–0.0) |
| IL tier (lowering + IL emit) | 64 ms (61–71) | 1.6 ms (1.5–2.4) |
| C backend (lowering + C emit) | 91 ms (86–93) | 2.4 ms (2.2–5.4) |

### paged_list

modules 8; functions 195; instructions 12135; cLines 41

| phase | first in a fresh process (JIT cold) | warm (iterations 2 on) |
|---|---|---|
| host creation | 1.0 ms (0.9–1.1) | 1.2 ms (0.4–2.6) |
| whole compile (VM tier) | 522 ms (499–533) | 156 ms (67–236) |
| parse entry | 25 ms (25–30) | 4.1 ms (0.7–7.4) |
| manifest+setup | 42 ms (41–46) | 1.5 ms (1.3–2.2) |
| lower entry | 12 ms (4–12) | 0.1 ms (0.0–0.2) |
| read+parse imports | 67 ms (64–78) | 27 ms (14–59) |
| type-check + emit bytecode | 355 ms (343–362) | 126 ms (43–191) |
| analyzers | 1.3 ms (1.3–1.4) | 0.0 ms (0.0–0.1) |
| IL tier (lowering + IL emit) | 208 ms (202–227) | 119 ms (92–207) |
| C backend (lowering + C emit) | 54 ms (52–55) | 1.5 ms (0.9–2.6) |

