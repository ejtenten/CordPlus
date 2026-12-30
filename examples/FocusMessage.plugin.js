// @id focus_message
// @name Focus Message
// @author CordPlus
// @version 1.0.0
// @description Mark one message locally and clear the mark from its inline button.
// @permissions ui.integrate,ui.modify

let mark, clear;

function reset() {
    if (mark) mark.remove();
    if (clear) clear.remove();
    mark = clear = null;
}

function focusMessage({id}) {
    if (mark) {
        mark.update({targetId:id});
        clear.update({targetId:id});
        return;
    }
    mark = api.ui.patchMessage({targetId:id, stripe:"#987CFF", hideQuickReactions:true});
    clear = api.ui.addButton("message", {targetId:id, label:"Clear mark", onClick:reset});
}

definePlugin({
    start() {
        api.contextMenu.add("message", {label:"Mark this message", onClick:focusMessage});
    },
    stop:reset
});
