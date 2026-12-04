# Windows em Dia

Utilitário portátil em C# e Windows Forms para Windows 10 e 11, usando o .NET Framework 4.8 ou posterior. Abra `WindowsEmDia.exe` diretamente. Para compilar o código-fonte, execute `Compilar.cmd`. O executável distribuído está sem assinatura digital.

| Tela | O que você pode fazer |
| --- | --- |
| Gerenciador de espaço | Analisar uma unidade ou pasta, navegar com duplo clique, filtrar resultados e localizar itens no Explorer. A lista de revisão usa extensão, tamanho e idade como critérios. Avalie cada arquivo antes de apagar. |
| Limpeza | Marcar temporários e caches do perfil padrão do Chrome, Edge e Brave. A prévia lista arquivos elegíveis com pelo menos sete dias. Após a confirmação, a exclusão é permanente. Arquivos em uso, alterados ou protegidos são preservados. |
| Debloat | Consultar e desinstalar uma lista de aplicativos opcionais da Microsoft Store da conta atual. A remoção pode apagar os dados locais do app escolhido. |
| Inicialização | Pausar e reativar entradas da chave `Run` do usuário atual. O aplicativo guarda o comando original no registro do usuário. As alterações valem no próximo logon. |
| Manutenção | Criar um ponto de restauração e otimizar uma unidade fixa. O Windows solicita elevação quando necessário. A criação do ponto depende da Proteção do Sistema e dos limites do próprio Windows. |

Os tamanhos da análise representam a soma dos tamanhos lógicos dos arquivos visíveis. Compressão, hard links e permissões podem fazer essa soma divergir do espaço usado da unidade. Pastas inacessíveis, pontos de montagem e outros links de sistema de arquivos são ignorados.

Documentação da Microsoft

- [Checkpoint-Computer](https://learn.microsoft.com/powershell/module/microsoft.powershell.management/checkpoint-computer)
- [defrag](https://learn.microsoft.com/windows-server/administration/windows-commands/defrag)
- [Remove-AppxPackage](https://learn.microsoft.com/powershell/module/appx/remove-appxpackage)
