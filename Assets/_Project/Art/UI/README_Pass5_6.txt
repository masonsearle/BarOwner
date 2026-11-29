Pint Pullers - UI art passes 5 + 6 (copy into Assets/_Project/Art/UI/)
All PNG, sRGB, transparent background unless noted. Sprite (2D and UI), Mesh Type Full Rect for 9-slices.

Logo (pass 5)
  UI_Logo_PintPullers.png          2048x720  enamel pub-sign board, gold lettering, foaming pint between the words.
                                            Tested at 230x87 (Steam small capsule size): reads clearly.
  UI_Logo_PintPullers_Square.png   512x512   square badge for the app icon / socials (reads at 48 px).

Kit (pass 6)                         size      9-slice border
  UI_Check_Box.png                  64x64     20 all sides
  UI_Check_Tick.png                 64x64     -        (place over the box, same rect)
  UI_Slider_Track.png               256x32    16 left/right (0 top/bottom)
  UI_Slider_Fill.png                256x32    16 left/right   (sits exactly over the track)
  UI_Slider_Knob.png                64x64     -        pivot centre
  UI_Tab.png / UI_Tab_On.png        220x80    24 all sides
  UI_Icon_Lock.png                  128x128   -        readable at 24 px
  UI_Ribbon.png                     1024x160  - (or 9-slice 240 left/right, 40 top/bottom if you stretch it) - text area is the
                                            red field, x 168..856, y 38..122 at art size
  UI_Laptop_Wallpaper.png           2960x1680 opaque. No old pub name: Pint Pullers sign over a warm bar-back.

Source/ holds the Python (PIL) scripts that generated every image, for the licences/AI-content file.
Fonts used: Abril Fatface (OFL, already in Art/UI as UI_Font_Sign.ttf).
