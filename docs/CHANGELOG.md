# What changed from 3.3.0.0 to 4.0.0.1

[Português](pt-BR/MUDANCAS.md)

Measured and tried on a Lumia 950 XL (Windows 10 Mobile 15254, ARM) and on Windows 10 (x64), except where
the last section says otherwise.

## Reported bugs

| Report | Cause | Now |
|---|---|---|
| "Next" in full screen left full screen and opened the keyboard | Changing the video closed full screen, and the focus fell on the search box | The next video plays in full screen and the keyboard stays closed |
| Few comments, in a different order | Only the first page (about 20) was requested, and comments were shown in the order their texts arrived | The list asks for more as it is scrolled and follows YouTube's own order |
| A link opened the video only the second time | With the app closed and nobody signed in, the app went to the sign-in page and forgot the link | The first click opens the video |
| Dragging the progress bar jumped to the next video | Some links from YouTube stop after the first minute; the missing part was taken for the end of the video | The app looks for complete links before playing, and fetches new ones at the same point if a part is refused. If that fails too, it stops there and the play button tries again |

YouTube itself varies the order of the comments a little between two requests, so it may differ from the site.

## Recommendations and account
- With the e-mail and password sign-in, Home, its categories and Subscriptions are the same feeds youtube.com serves.
- With only the QR code, YouTube treats the app as a TV: own recommendations, but the fixed TV categories.
- Without an account, Home keeps loading and follows what was watched on the device.
- The app opens on Home instead of the sign-in page. E-mail and password come first; the QR code explains its limits.
- "Not interested", "Don't recommend channel" and "Undo" in the three-dot menu of the cards.
- A notice with a "Sign in" button when Google refuses a stored sign-in, instead of empty pages.

## Player
- The video stays at the top while the page scrolls, as on Android.
- Gestures: pinch to zoom, swipe up for full screen, swipe down to leave it or to minimise.
- Mini-player: follows the finger, rests in the four corners, hides behind the edge, double tap enlarges it,
  round corners.
- Sleep timer, repeat, stable volume, chapters, transcript, most replayed part, end screens, cards, caption style.
- Cast to a TV with the code the TV shows.

## Comments, posts and Shorts
- GIFs in comments. YouTube only sends them as animated WebP, which Windows 10 Mobile cannot open, so the app
  has its own reader.
- "Newest" order, all replies, and comments which only hold a GIF (they used to be dropped).
- Channel posts in Home, in Subscriptions and in the channel, with pictures, polls and comments.
- Changing from one Short to the next takes about 1.1 s instead of 2.4 to 4 s.

## Pages
- Search with history, suggestions, chips and filters. Settings in groups. Playlist, channel and You pages redone.
- Pull down to refresh. The top bar hides while scrolling down.
- Texts reviewed in every language of the app; numbers are shortened the way each language does it.
- "Members only" mark on the videos that a channel keeps for its members, in YouTube's own words for each language.
- Thumbnails use `maxresdefault` unless another quality is chosen in the settings. Where YouTube has no such file,
  the next smaller one is shown. Playlist covers follow the same choice.
- The channel pictures next to the videos are shown unless they are switched off in the settings.

## Speed
- Home, Subscriptions and You stay in memory, so returning to them does not build them again.
- Own JSON reader: the one of Windows took a Lumia many seconds for a watch page.
- Channel pictures arrive about five times faster, and the parts below a video load at the same time.
- Lists scroll at 50 to 60 frames per second on the Lumia 950 XL.

## Other faults corrected
- The app closed when it was minimised or when returning to Home.
- Black gaps between the cards while scrolling, and a cut logo while the top bar was hiding.
- The page stopped turning after a second link; Back in full screen left the page broken.
- Wrong numbers of subscribers, missing view counts, "1 replies", white text in the light theme.
- Cards without a channel name showed "Unknown" in English, whatever the language of the app.

## Known limits
- Opening a page still stops the screen briefly: about 0.4 s for Shorts and You, up to 0.9 s for a video.
- Not available: voice search, incognito, creating videos, Remix, purchases, reporting.
- Arabic, Hebrew, Persian and Urdu fall back to English; right-to-left pages are not supported.

## Not tested for real
- Anything that changes an account: like, subscribe, comment, vote, save, create a playlist, "Not interested".
- Casting to a physical TV (the service answered, the TV was simulated) and a video with a real card.
- GIFs inside posts on the phone with the new reader.
- The translations were not checked by native speakers.
