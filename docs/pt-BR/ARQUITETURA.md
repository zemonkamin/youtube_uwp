# Como o código está organizado

[English](../ARCHITECTURE.md)

Um único projeto UWP, `YouTube/YouTube.csproj`, para celular (ARM) e PC (x86, x64). As classes grandes são divididas em
arquivos `partial`: `Video.*.cs` é uma página, `Config.*.cs` é uma classe. A maioria dos arquivos começa dizendo para que serve.

## Início e navegação
- `App.xaml.cs` inicia o app, lê os links (`ParseYouTubeNavigationTarget`) e abre a página deles
  (`NavigateToYouTubeTarget`), com o app fechado ou aberto.
- `Navbar` é a barra de cima com a busca, `Tabbar` a barra de abas, `PageTitleBar` o topo das páginas internas.
- `TabPageCache` mantém Início, Inscrições e Você na memória. `ResponsiveLayout` diferencia celular e PC.

## Conversa com o YouTube (`Innertube/`)
| Arquivo | Para que serve |
|---|---|
| `Config.cs` | Pedidos e leitura das respostas: feeds, vídeos, canais, comentários |
| `Config.PersonalHome.cs`, `Config.GuestHome.cs`, `GuestSession.cs` | Início com e sem conta |
| `Config.Subscriptions.cs`, `Config.Posts.cs`, `Config.Notifications.cs`, `Config.Feedback.cs` | Inscrições, posts, o sino, "Não tenho interesse" |
| `Config.VideoExtras.cs` | Capítulos, trecho mais repetido, telas finais, cards, transcrição |
| `OAuthClient.cs`, `TvSignInClient.cs` | Login por QR code |
| `WebAccountSession.cs` | Login por e-mail e senha. Só a página do Google vê a senha; a sessão é guardada criptografada para o usuário do Windows |
| `PlaybackResolver.cs`, `PlayerNSig.cs`, `Live*.cs` | Endereços do vídeo, sua assinatura, transmissões ao vivo |
| `LoungeSession.cs` | Controle remoto de uma TV |
| `Json.cs`, `FastJson.cs` | Leitor de JSON feito de objetos simples, muito mais rápido no celular que o do Windows |

**Dois logins.** O QR code dá um token de TV, que o YouTube só aceita nos feeds de TV. A sessão web recebe o que o
youtube.com mostra. Quando existem os dois, a sessão web decide as recomendações.

## Vídeo
- `CustomVideoPlayer.*.cs`: imagem, botões, gestos, extras, ao vivo e transmissão.
- `Video.*.cs`: a página em volta. `CompactLayout` é o arranjo em pé, `MinimizeDrag` o caminho até o miniplayer.
- `PhoneMiniPlayer.cs` é o miniplayer do celular; `MiniPlayer.cs` e `DesktopMiniPlayerWindow.cs` são os do PC.
- `DashDemuxer.cs`, `LiveMediaSource.cs` e `Mp4DownloadMuxer.cs` cuidam dos fluxos e downloads.
- `Shorts.*.cs` e `CustomShortsPlayer` são a página de Shorts e o player dela.

## Comentários e GIFs
1. `Config.GetCommentsAsync` pede uma página e `VideoParser.ParseComments` a lê. `OrderComments` põe os comentários na
   ordem da lista do YouTube, e `AttachPictures` acrescenta os GIFs.
2. `CommentFeed` é a lista na tela. Ela pede a próxima página quando o fim se aproxima.
3. `CommentPicture` mostra o GIF. Todos os comentários com o mesmo GIF dividem um `CommentPicturePlayer`, que lê fora da
   thread da tela e descansa quando o GIF não está visível. Até 12 MB de arquivos ficam na memória.
4. `WebPAnimation` lê o arquivo: `Vp8Picture` para imagens com perda (RFC 6386), `Vp8LPicture` para as sem perda e a
   transparência. Os planos foram comparados bit a bit com o ffmpeg, e as imagens sem perda com a libwebp.

## Idiomas
`Strings/<idioma>/Resources.resw`, usados por `Localization.cs` e `x:Uid`. Um texto novo precisa de uma entrada em cada
pasta. `CompactNumber.cs` abrevia os números.

## Bom saber
- O Windows 10 Mobile só recorta retângulos; os cantos redondos de vídeo em movimento vêm do `RoundedClip`.
- Numa linha reciclada de lista, `<ContentPresenter Content="{Binding}">` fica preso ao primeiro item. Use `ContentControl`.
- No celular, uma `TextBox` com foco abre o teclado. Por isso o `Navbar` só deixa a busca receber o foco quando é tocada.
- Com a tela do celular apagada, o app fica sem internet.
- O YouTube decide por visitante anônimo se os links acabam depois de um minuto (HTTP 403 dali em diante). O
  `PlaybackResolver` pede dois bytes perto do fim e troca de visitante quando eles são recusados.
- Uma `MediaStreamSource` só sabe dizer "fim do fluxo", mesmo quando um download falha. O
  `CustomVideoPlayer.GuardBrokenEnd` separa os dois casos com `DashDemuxer.HasFailed`.
