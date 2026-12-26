# How the code is arranged

[Português](pt-BR/ARQUITETURA.md)

One UWP project, `YouTube/YouTube.csproj`, for phones (ARM) and PCs (x86, x64). Large classes are split into
`partial` files: `Video.*.cs` is one page, `Config.*.cs` is one class. Most files start by saying what they are for.

## Start and navigation
- `App.xaml.cs` starts the app, reads links (`ParseYouTubeNavigationTarget`) and opens their page
  (`NavigateToYouTubeTarget`), with the app closed or open.
- `Navbar` is the top bar with the search box, `Tabbar` the bar of tabs, `PageTitleBar` the top of inner pages.
- `TabPageCache` keeps Home, Subscriptions and You in memory. `ResponsiveLayout` tells phone from PC.

## Talking to YouTube (`Innertube/`)
| File | Purpose |
|---|---|
| `Config.cs` | Requests and the reading of their answers: feeds, videos, channels, comments |
| `Config.PersonalHome.cs`, `Config.GuestHome.cs`, `GuestSession.cs` | Home with and without an account |
| `Config.Subscriptions.cs`, `Config.Posts.cs`, `Config.Notifications.cs`, `Config.Feedback.cs` | Subscriptions, posts, the bell, "Not interested" |
| `Config.VideoExtras.cs` | Chapters, most replayed part, end screens, cards, transcript |
| `OAuthClient.cs`, `TvSignInClient.cs` | QR code sign-in |
| `WebAccountSession.cs` | E-mail and password sign-in. Only Google's page sees the password; the session is stored encrypted for the Windows user |
| `PlaybackResolver.cs`, `PlayerNSig.cs`, `Live*.cs` | Addresses of the video, its signature, live streams |
| `LoungeSession.cs` | Remote control of a TV |
| `Json.cs`, `FastJson.cs` | JSON reader made of plain objects, much faster on a phone than the one of Windows |

**Two sign-ins.** The QR code gives a TV token, which YouTube accepts only for the TV feeds. The web session gets
what youtube.com shows. When both exist, the web session decides the recommendations.

## Video
- `CustomVideoPlayer.*.cs`: picture, buttons, gestures, extras, live and cast.
- `Video.*.cs`: the page around it. `CompactLayout` is the portrait arrangement, `MinimizeDrag` the way to the mini-player.
- `PhoneMiniPlayer.cs` is the mini-player of the phone, `MiniPlayer.cs` and `DesktopMiniPlayerWindow.cs` those of the PC.
- `DashDemuxer.cs`, `LiveMediaSource.cs` and `Mp4DownloadMuxer.cs` handle streams and downloads.
- `Shorts.*.cs` and `CustomShortsPlayer` are the Shorts page and its player.

## Comments and GIFs
1. `Config.GetCommentsAsync` asks for a page and `VideoParser.ParseComments` reads it. `OrderComments` puts the comments in the
   order of YouTube's list, and `AttachPictures` adds the GIFs.
2. `CommentFeed` is the list on the screen. It asks for the next page when the end gets close.
3. `CommentPicture` shows the GIF. All comments with the same GIF share one `CommentPicturePlayer`, which reads outside
   the UI thread and rests while the GIF is out of sight. Up to 12 MB of files stay in memory.
4. `WebPAnimation` reads the file: `Vp8Picture` for lossy pictures (RFC 6386), `Vp8LPicture` for lossless ones and
   transparency. Its planes were compared bit by bit with ffmpeg, and its lossless pictures with libwebp.

## Languages
`Strings/<language>/Resources.resw`, used through `Localization.cs` and `x:Uid`. A new text needs an entry in every
folder. `CompactNumber.cs` shortens numbers.

## Worth knowing
- Windows 10 Mobile cuts only rectangles; round corners of live video come from `RoundedClip`.
- Inside a recycled list row, `<ContentPresenter Content="{Binding}">` keeps the first item. Use `ContentControl`.
- On a phone, a focused `TextBox` opens the keyboard. `Navbar` therefore lets the search box take the focus only when it is touched.
- With the phone's screen off, the app has no internet.
- YouTube decides per anonymous visitor whether its links end after about a minute (HTTP 403 from there on).
  `PlaybackResolver` asks for two bytes near the end and changes the visitor when they are refused.
- A `MediaStreamSource` can only say "end of stream", also after a failed download. `CustomVideoPlayer.GuardBrokenEnd`
  tells the two apart through `DashDemuxer.HasFailed`.
