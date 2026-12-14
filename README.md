# Windows em Dia

Utilitário portátil em C# e Windows Forms para Windows 10 e 11, usando o .NET Framework 4.8 ou posterior. Abra `WindowsEmDia.exe` diretamente. Para compilar o código-fonte, execute `Compilar.cmd`. O executável distribuído está sem assinatura digital.

| Tela | O que você pode fazer |
| --- | --- |
| Gerenciador de espaço | Veja os maiores arquivos, a distribuição por tipo e sugestões de instaladores e compactados antigos. Use **Buscar duplicados** para comparar conteúdo por SHA-256 a partir de 1 MB. Dê duplo clique nas pastas para navegar e use **Mostrar no Explorer** para revisar os arquivos. |
| Limpeza | Marque temporários, cache do Windows Update, relatórios de erro, cache do DirectX, cache local padrão do npm e caches do perfil padrão de Chrome, Edge e Brave. A prévia lista arquivos elegíveis com pelo menos sete dias. Após a confirmação, a exclusão é permanente. Arquivos em uso, alterados ou protegidos são preservados. |
| Debloat | Catálogo com mais de 40 apps opcionais. Perfis de remoção: **desempenho** (marca tudo) e **desempenho e trabalho** (preserva Teams, Outlook, Email e Calendário, Notas, To Do e outros apps de trabalho). Também é possível **desativar o Edge** sem desinstalar (para o segundo plano, o início acelerado e as atualizações) e reativá-lo depois. O modo avançado atua nos perfis existentes e nos novos usuários. A remoção pode apagar dados locais. |
| Inicialização | Pausar e reativar entradas da chave `Run` do usuário atual. O aplicativo guarda o comando original no registro do usuário. As alterações valem no próximo logon. |
| Manutenção | Criar um ponto de restauração (ativa a Proteção do Sistema se estiver desligada e ignora o limite de 24 h do Windows, restaurando a configuração depois), abrir a Restauração do Sistema, reparar o Windows (DISM + SFC), limpar componentes antigos, esvaziar a lixeira, limpar o cache DNS, desativar a hibernação e otimizar uma unidade fixa. O Windows solicita elevação quando necessário. |
| Desempenho | Planos de energia e **perfis de desempenho** (jogos, desempenho e trabalho, trabalho, padrão). Cada perfil só marca uma lista de ajustes: você escolhe o que ativar ou desfazer antes de aplicar, com ponto de restauração opcional. O perfil de trabalho mantém impressoras e apps de trabalho. |
| Internet | **Velocidade** (download, upload, latência, oscilação e o servidor em que você está), **ping** para DNS, regiões de jogos e serviços conhecidos ou qualquer endereço, **traçar rota** com leitura do resultado e **reparos de rede**: comparar e trocar o DNS, limpar cache DNS, renovar IP e redefinir Winsock e TCP/IP. O teste usa os servidores públicos da Cloudflare. |

Selecione **Sistema**, **Claro** ou **Escuro** na barra lateral. O modo **Sistema** acompanha a preferência do Windows ao abrir ou voltar ao aplicativo.

Os tamanhos da análise representam a soma dos tamanhos lógicos dos arquivos visíveis. Compressão, hard links e permissões podem fazer essa soma divergir do espaço usado da unidade. Pontos de montagem e pastas inacessíveis são ignorados. Os grupos de duplicados representam conteúdo idêntico no momento da busca. Revise os caminhos e a finalidade das cópias antes de decidir se vai apagar algum arquivo.

Documentação da Microsoft

- [Checkpoint-Computer](https://learn.microsoft.com/powershell/module/microsoft.powershell.management/checkpoint-computer)
- [defrag](https://learn.microsoft.com/windows-server/administration/windows-commands/defrag)
- [Remove-AppxPackage](https://learn.microsoft.com/powershell/module/appx/remove-appxpackage)
- [Remove-AppxProvisionedPackage](https://learn.microsoft.com/powershell/module/dism/remove-appxprovisionedpackage)
- [Opções de linha de comando do powercfg](https://learn.microsoft.com/windows-hardware/design/device-experiences/powercfg-command-line-options)
- [Comando de desinstalação do WinGet](https://learn.microsoft.com/windows/package-manager/winget/uninstall)
