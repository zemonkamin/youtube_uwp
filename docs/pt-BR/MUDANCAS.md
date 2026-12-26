# O que mudou da 3.3.0.0 para a 4.0.0.1

[English](../CHANGELOG.md)

Medido e testado num Lumia 950 XL (Windows 10 Mobile 15254, ARM) e no Windows 10 (x64), exceto o que está na
última seção.

## Bugs relatados

| Relato | Causa | Agora |
|---|---|---|
| "Próximo" em tela cheia saía da tela cheia e abria o teclado | A troca de vídeo fechava a tela cheia e o foco ia para a busca | O próximo vídeo toca em tela cheia e o teclado não abre |
| Poucos comentários e fora de ordem | O app pedia só a primeira página (cerca de 20) e mostrava na ordem em que os textos chegavam | A lista pede mais conforme se rola e segue a ordem do YouTube |
| O link só abria o vídeo na segunda vez | Com o app fechado e sem login, ele ia para a tela de login e esquecia o link | O vídeo abre no primeiro clique |
| Arrastar a barra de progresso pulava para o próximo vídeo | Alguns links do YouTube param depois do primeiro minuto, e a parte que faltava era tomada pelo fim do vídeo | O app procura links completos antes de tocar e, se uma parte for recusada, busca novos no mesmo ponto. Se nem assim der, ele para ali e o botão de play tenta de novo |

O próprio YouTube varia um pouco a ordem dos comentários a cada pedido, então ela pode diferir do site.

## Recomendações e conta
- Com login por e-mail e senha, o Início, as categorias e as Inscrições são os mesmos do youtube.com.
- Só com o QR code, o YouTube trata o app como uma TV: recomendações da conta, mas com as categorias fixas da TV.
- Sem conta, o Início continua carregando e acompanha o que foi assistido no aparelho.
- O app abre no Início, e não mais no login. E-mail e senha vêm primeiro; o QR code explica suas limitações.
- "Não tenho interesse", "Não recomendar canal" e "Desfazer" no menu de três pontinhos dos cartões.
- Aviso com o botão "Fazer login" quando o Google recusa um login guardado, em vez de páginas vazias.

## Player
- O vídeo fica fixo no topo enquanto a página rola, como no Android.
- Gestos: pinça para zoom, deslizar para cima para tela cheia e para baixo para sair dela ou minimizar.
- Miniplayer: acompanha o dedo, para nos quatro cantos, se esconde na borda, aumenta com toque duplo e tem
  cantos redondos.
- Timer, repetir, volume estável, capítulos, transcrição, trecho mais repetido, telas finais, cards e estilo da
  legenda.
- Transmitir para a TV com o código que ela mostra.

## Comentários, posts e Shorts
- GIFs nos comentários. O YouTube só os envia em WebP animado, que o Windows 10 Mobile não abre, então o app tem
  um leitor próprio.
- Ordem "Mais recentes", todas as respostas e os comentários só com GIF, que antes eram descartados.
- Posts dos canais no Início, em Inscrições e no canal, com fotos, enquetes e comentários.
- Passar de um Short para o próximo leva cerca de 1,1 s, em vez de 2,4 a 4 s.

## Telas
- Busca com histórico, sugestões, chips e filtros. Configurações em grupos. Playlist, canal e Você refeitos.
- Puxar para baixo para atualizar. A barra de cima se esconde ao rolar.
- Textos revisados em todos os idiomas do app; os números são abreviados do jeito de cada idioma.
- Selo "Só para membros" nos vídeos que o canal reserva aos membros, com o texto do próprio YouTube em cada idioma.
- As miniaturas usam `maxresdefault`, a não ser que outra qualidade seja escolhida nas configurações. Quando o YouTube
  não tem esse arquivo, aparece o próximo menor. As capas de playlist seguem a mesma escolha.
- As fotos dos canais ao lado dos vídeos aparecem, a não ser que sejam desligadas nas configurações.

## Velocidade
- Início, Inscrições e Você ficam na memória, então voltar a eles não os monta de novo.
- Leitor de JSON próprio: o do Windows levava muitos segundos num Lumia para a página de um vídeo.
- As fotos dos canais chegam cerca de cinco vezes mais rápido, e as partes abaixo do vídeo carregam ao mesmo tempo.
- As listas rolam a 50 a 60 quadros por segundo no Lumia 950 XL.

## Outras falhas corrigidas
- O app fechava ao ser minimizado ou ao voltar para o Início.
- Espaços pretos entre os cartões ao rolar, e o logo cortado enquanto a barra de cima se escondia.
- A tela parava de girar depois de um segundo link; Voltar em tela cheia estragava a página.
- Número errado de inscritos, visualizações ausentes, "1 respostas" e texto branco no tema claro.
- Cartões sem nome de canal mostravam "Unknown" em inglês, qualquer que fosse o idioma do app.

## Limites conhecidos
- Abrir uma página ainda para a tela por um instante: cerca de 0,4 s em Shorts e Você, até 0,9 s num vídeo.
- Não há busca por voz, modo anônimo, criação de vídeo, Remix, compras nem denúncia.
- Árabe, hebraico, persa e urdu abrem em inglês; telas da direita para a esquerda não são suportadas.

## Não testado de verdade
- O que muda a conta: curtir, inscrever-se, comentar, votar, salvar, criar playlist, "Não tenho interesse".
- Transmitir para uma TV física (o serviço respondeu, a TV foi simulada) e um vídeo com card real.
- GIFs dentro de posts no celular com o leitor novo.
- Nenhum falante nativo conferiu as traduções.
