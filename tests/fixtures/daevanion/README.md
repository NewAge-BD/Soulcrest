# Daevanion-Bildbelege

`nezekan-board.png` ist der reine Boardausschnitt des zuerst gelieferten Kleriker-Screenshots.

`marchutan-board.png` ist der reine Boardausschnitt eines eigenen Spielbilds vom 2026-12-24 (auf 1920 Pixel Breite
verkleinert, ohne Kontostände). Es sichert kleine Nodes, deren Rahmen einen Pixel neben dem berechneten Raster liegt.

Die fünf `vaizel-animation-*.png` stammen aus dem Nutzervideo `Board_animation.mov`
vom 2026-10-21 (1920×1080, 60000/1001 fps). Die Originalaufnahme bleibt unverändert und lokal
in `Beispieldaten`; sie gehört nicht in Git. Die Fixtures enthalten ausschließlich das Board:
Ausschnitt x=280, y=104, Breite/Höhe=968, ohne Kontostände oder andere private Angaben.

| Phase | Frame (ab 0) | Zeit |
| --- | ---: | ---: |
| early | 0 | 0,0000 s |
| peak | 216 | 3,6036 s |
| trough | 258 | 4,3043 s |
| selected-minimum | 80 | 1,3347 s |
| contour-minimum | 217 | 3,6203 s |

Sie belegen die schwache und starke blaue Animation levelbarer Nodes sowie die goldene
Auswahlmarkierung auf Vaizel. Die beiden Minimumphasen sichern besonders kurze Motiv- und
Konturausfälle der bisherigen Erkennung ab. Belegungsmaske, native Node-Typen und Boni kommen weiterhin
aus dem Katalog; aus der Leuchtfarbe wird kein Fortschritt oder Node-Inhalt abgeleitet.
