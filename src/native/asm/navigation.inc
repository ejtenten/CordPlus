; The account panel's gear is built on the UI thread. Installations with
; no bundled plugins omit this call site entirely.
Gear PROC
    call BootPlugins
    lea rax, GearTitle
    jmp GearContinue
Gear ENDP

; UserSettings owns the entire settings frame, independently of PageScroller.
; Forward the live view context as the fourth argument.
FrameWithPrompt PROC
    mov r9, [rbp+8D0h]
    jmp RenderFrame
FrameWithPrompt ENDP

; The native loop has two counters, the visual group and the byte cursor in
; its six-record table. Give the extra group one iteration without advancing
; the native cursor. The regular page-list filter and destructor still run.
NextCategory PROC
    cmp rcx, AfterGames
    jne existing
    cmp byte ptr [rbp+1478h], 0       ; no entry in Discord's search index
    jne searching
    sub rsi, 40h
    lea rax, PluginPages
    mov ecx, 2
    jmp UsePages
searching:
    inc rcx
    jmp CategoryLoop
existing:
    lea rcx, NativeCategories
    jmp ReadPages
NextCategory ENDP

Heading PROC
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne NativeHeading
    mov dword ptr [rcx], 2           ; regular section header
    add rcx, 8
    lea rdx, GroupLabel
    mov r8d, 8
    jmp MakeString
Heading ENDP

; The sidebar has finished building one AnyElement per menu item.
; Pass the output vector along with the native menu iterator.
SidebarRows PROC
    lea rdx, [rbp+228h]
    jmp FinishSidebar
SidebarRows ENDP

; The two consecutive leaves share the native route. The iterator is
; advanced before draw, so its end identifies the Settings row.
RowTag MACRO
    LOCAL done
    xor edx, edx
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne done
    mov rdx, [rbp+NextRow]
    cmp rdx, [rbp+EndRows]
    sete dl
    inc dl
done:
ENDM

Highlight PROC
    cmp al, ViewRoute
    jne keep
    RowTag
    cmp dl, ShowPlugins
    je keep
    mov al, 0ffh                     ; no matching row in this group
keep:
    mov byte ptr [rbp+SelectedRow], al
    jmp DrawRow
Highlight ENDP

; Used for both the GPUI row id and the displayed title.
RowTitle PROC
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne NativeTitle
    mov rdx, [rbp+NextRow]
    cmp rdx, [rbp+EndRows]
    je SettingsTitle
    lea rdx, PluginsLabel
    mov r8d, 7
    jmp MakeString
RowTitle ENDP
SettingsTitle PROC
    lea rdx, SettingsLabel
    mov r8d, 8
    jmp MakeString
SettingsTitle ENDP

RowIcon PROC
    mov si, word ptr [rcx+rax*2]
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne done
    mov si, 177h                    ; Link
    mov rax, [rbp+NextRow]
    cmp rax, [rbp+EndRows]
    jne done
    mov si, 223h                    ; Settings.svg
done:
    mov byte ptr [rbp+1972h], 1
    jmp SetRowIcon
RowIcon ENDP

; The 96-byte on-click capture ends in a one-byte page and seven bytes
; of padding. Store the subview discriminator alongside the page.
ClosureTag PROC
    mov al, byte ptr [rbp+RowPage]
    push rdx
    RowTag
    mov byte ptr [rbp+49h], dl
    pop rdx
    jmp SaveClosure
ClosureTag ENDP

Subnav PROC
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne existing
    ; A leaf never needs the native route's two subnav animation ids.
    movaps xmm6, xmm7
    jmp DoneSubnav
existing:
    lea rax, [rbp+RowPage]
    jmp BeginSubnav
Subnav ENDP

RowClick PROC
    mov PromptOpen, 0
    mov r14b, [r12]
    lea r8, [rbp-50h]
    mov al, [r12+1]
    mov ShowPlugins, al
    test al, al
    jnz SelectView                  ; Phoenix's own page setter
    jmp SelectRow
RowClick ENDP

PageChange PROC
    mov r15, rdx
    mov rbx, rcx
    cmp byte ptr [rcx+CurrentPage], ViewRoute
    je done
    mov PromptOpen, 0
    mov ShowPlugins, 0
done:
    movzx ecx, byte ptr [rbx+CurrentPage]
    xor edx, edx
    cmp ShowPlugins, 0
    setne dl
    call OnPage
    mov rcx, rbx
    mov rdx, r15
    jmp NotifyPage
PageChange ENDP

PageTitle PROC
    cmp dl, ViewRoute
    jne NativeTitle
    cmp ShowPlugins, 2
    je SettingsTitle
    cmp ShowPlugins, 1
    jne NativeTitle
    lea rdx, PluginsLabel
    mov r8d, 7
    jmp MakeString
PageTitle ENDP

PageBody PROC
    movzx eax, byte ptr [r15+CurrentPage]
    cmp eax, ViewRoute
    jne DispatchPage
    cmp ShowPlugins, 0
    je DispatchPage
    mov rcx, [rbp+5F8h]
    mov rdx, r13
    cmp ShowPlugins, 2
    je settings
    mov r8, [rbp+670h]              ; this settings window
    call RenderPlugins
    jmp PageDone
settings:
    call RenderSettings
    jmp PageDone
PageBody ENDP
