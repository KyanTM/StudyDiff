# Local benchmark results

One elapsed-time observation per scenario using a Release build. Includes local I/O where indicated. Timing depends on hardware, filesystem cache and concurrent load.

Runtime 10.0.16, 20 logical processors, Microsoft Windows NT 10.0.26300.0.

| Scenario | Elapsed |
|---|---:|
| Extract 200 slides | 649 ms |
| Extract 500 text pages | 3412 ms |
| Extract 180 Word sections with 2,160 body paragraphs | 46 ms |
| Compare 200 highly repetitive slides | 151 ms |
| Import and index 200 course documents | 10308 ms |
| Search in a 200-document workspace | 11 ms |
| Four concurrent duplicate import requests | 509 ms |

