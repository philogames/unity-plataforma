using UnityEngine.Scripting;

// O LINKER DA BUILD JOGA FORA O ASSEMBLY DE PACOTE QUE NINGUÉM REFERENCIA, e este é assim de propósito: ele se registra
// sozinho (RuntimeInitializeOnLoadMethod), e o jogo não o conhece. Sem esta linha, a build IL2CPP sai sem a Steam e sem
// nenhum erro: o log só não traz o "[Steam] conectada". Aconteceu na build 1.0.0 do Diorama Theme Park (14/12/2026). No
// editor não aparece, porque lá nada é removido.
[assembly: AlwaysLinkAssembly]
