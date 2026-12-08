# Third-party notices

## Big Buck Bunny

The PageCurl demo includes an eight-second silent excerpt and one still from
*Big Buck Bunny*.

- Copyright © 2008 Blender Foundation and the Peach project contributors
- Written and directed by Sacha Goedegebure
- Source: [Blender Foundation 320×180 MP4](https://download.blender.org/peach/bigbuckbunny_movies/BigBuckBunny_320x180.mp4.zip)
- Source archive SHA-256: `109e3ede8790bd633f374ca311d9cc61dce8d7f98f5b0797ca98199c9fbceedf`
- License: [Creative Commons Attribution 3.0](https://creativecommons.org/licenses/by/3.0/)

The demo uses seconds 01:00 through 01:08, removes the audio track, transcodes
the video to H.264, and extracts the still at 01:04. Blender Foundation does
not endorse PageCurl.Maui.

## Magazine scene pictures

The four full-bleed pictures in the demo's Magazine scene (coast, dunes, lake
and northern lights) are not third-party media. They are drawn in code at run
time by `src/PageCurl.Demo/MagazineSpreadImages.cs`, part of this repository
and covered by its license. No image file is bundled or downloaded for them.

## Book scene text

The demo's Book scene bundles the first two chapters ("Down the
Rabbit-Hole" and "The Pool of Tears") of *Alice's Adventures in Wonderland*
by Lewis Carroll (1832–1898), first published in 1865, in
`src/PageCurl.Demo/Book/alice-chapters-1-2.txt`.

- License: public domain. The author died more than 100 years ago.
- Source: Project Gutenberg eBook #11 (The Millennium Fulcrum Edition 3.0),
  plain-text release last updated June 26, 2025, downloaded once while the
  scene was written. The demo downloads nothing at build or run time.
- Source file SHA-256: `01b38ea4c710a84bc18d0bd41271a5a1a92b94e97b2812f4dece97d4a694725e`
- Changes: only chapters I and II are kept, with Unix line endings and
  trailing spaces removed; the words are unchanged. The
  Project Gutenberg license header, footer and trademark are removed, as
  section 1.C of that license permits for a public-domain work.

The page layout, title page and typesetting are this repository's own work.
