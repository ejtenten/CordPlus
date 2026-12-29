// @id clear_links
// @name ClearLinks
// @author ejten
// @version 1.1.0
// @description Remove tracking parameters from outgoing links.
// @permissions links.removeParams
// @setting amazon true Remove Amazon referral tags
// @setting youtube true Remove YouTube share IDs

// Remove these tracking keys on every site.
const common = ["fbclid", "gclid", "dclid", "msclkid", "mc_cid", "mc_eid", "ttclid"];

// Each site has its own list. Keep product IDs, search terms and video timestamps.
const sites = {
    "temu.com": ["_x_ads_channel", "_x_ads_sub_channel", "_x_ads_account",
                 "_x_ads_set", "_x_ads_id", "_x_sessn_id", "refer_page_name",
                 "refer_page_id", "refer_page_sn", "share_uid"],
    "aliexpress.com": ["spm", "aff_fcid", "aff_fsk", "aff_platform", "aff_trace_key"],
    "ebay.com": ["mkcid", "mkevt", "mkrid", "campid", "customid", "toolid"],
    "allegro.pl": ["bi_s", "bi_m", "bi_c", "bi_t", "bi_d"],
    "instagram.com": ["igsh", "igshid"],
    "facebook.com": ["mibextid", "__tn__", "__cft__"],
    "tiktok.com": ["_t", "_r", "share_app_id", "share_link_id", "sender_device"],
    "x.com": ["s", "t"],
    "twitter.com": ["s", "t"],
    "spotify.com": ["si"],
    "reddit.com": ["share_id", "share_source"]
};

const amazon = ["amazon.pl", "amazon.com", "amazon.de", "amazon.co.uk", "amazon.fr",
                "amazon.es", "amazon.it", "amazon.ca", "amazon.co.jp", "amazon.com.au"];

function cleanLink(link) {
    const remove = link.params.remove;
    common.forEach(remove);

    for (const key of link.params.keys()) {
        if (key.startsWith("utm_")) remove(key);
    }

    for (const domain of Object.keys(sites)) {
        if (link.matchesDomain(domain)) sites[domain].forEach(remove);
    }

    if (api.settings.amazon && amazon.some(link.matchesDomain)) {
        ["tag", "ref", "linkcode"].forEach(remove);
    }

    if (api.settings.youtube && (link.matchesDomain("youtube.com") || link.matchesDomain("youtu.be"))) {
        remove("si");
    }
}

definePlugin({
    onBeforeLinkSend: cleanLink
});
