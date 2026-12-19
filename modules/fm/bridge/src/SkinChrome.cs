extern alias UnityCore;
using System;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// Skin FM Immersion, couche « habillage » (0.10.0, avec le réglage SkinEnJeu) : donne aux écrans de FM27 eux-mêmes
// l'allure « Jour de match ». La palette (SkinPalette) ne change que les couleurs des feuilles de style ; ici on
// retouche l'interface du jeu là où elle est construite, en mémoire, par des styles posés sur ses éléments :
// - barres du haut : le dégradé aux couleurs du club est retiré, fond presque noir, filet ambre sous le menu ;
// - fond des écrans : l'image du jeu est masquée, fond bleu nuit uni ;
// - tuiles (blocs de tous les écrans) : panneau bleu nuit à angles vifs, liseré ambre en tête.
// Les éléments sont retrouvés par leur nom dans l'arbre du jeu (relevé du 19/12/2026). Aucun fichier du jeu n'est
// modifié et rien n'est envoyé au jeu ; relancer FM27 sans SkinEnJeu remet tout. Création originale de FM Immersion.
public class SkinChrome : MonoBehaviour
{
    public SkinChrome(IntPtr p) : base(p) { }

    const string Done = "fmi-habille";
    static readonly Color Tile = new(0.067f, 0.118f, 0.2f, 0.94f);

    bool _stopped;
    int _errors, _tiles;
    float _next;

    void Update()
    {
        if (_stopped || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        try
        {
            var root = GameUi.Root();
            if (root == null) return;
            Bars(root);
            foreach (var zone in new[] { "MenuBody", "ReportBody", "CardBody", "MenuBodyMatch" })
            {
                var z = GameUi.Child(root, zone);
                if (z != null) Tiles(z, 0);
            }
        }
        catch (Exception e) { Fail(e); }
    }

    void Bars(VisualElement root)
    {
        var title = GameUi.Child(root, "MenuTitle");
        var nav = title == null ? null : GameUi.Find(title, "MainNav", 0);
        if (nav != null && !nav.ClassListContains(Done))
        {
            nav.AddToClassList(Done);
            var g = GameUi.Child(nav, "Gradients");
            if (g != null) g.style.display = DisplayStyle.None;
            nav.style.backgroundColor = Affiche.Bar;
            nav.style.borderBottomWidth = 2;
            nav.style.borderBottomColor = Affiche.Amber;
            Plugin.Log.LogInfo("Skin FM Immersion : barre du menu habillée.");
        }
        var second = title == null ? null : GameUi.Find(title, "SecondaryNavigationBar", 0);
        if (second != null && !second.ClassListContains(Done))
        {
            second.AddToClassList(Done);
            var g = GameUi.Find(second, "EntityGradient", 0);
            if (g != null) g.style.display = DisplayStyle.None;
            second.style.backgroundColor = Affiche.Night;
            second.style.borderBottomWidth = 1;
            second.style.borderBottomColor = Affiche.Line;
        }
        var back = GameUi.Child(root, "Background");
        if (back != null && !back.ClassListContains(Done))
        {
            back.AddToClassList(Done);
            var img = GameUi.Find(back, "background_image", 0);
            if (img != null) img.style.display = DisplayStyle.None;
            back.style.backgroundColor = Affiche.Night;
        }
    }

    // Les tuiles du jeu s'appellent toutes « layout-block-base-container ». On ne descend pas dans une tuile déjà
    // habillée : le parcours reste court même sur un écran de plusieurs milliers d'éléments.
    void Tiles(VisualElement e, int depth)
    {
        if (depth > 60) return;
        var n = e.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = e[i];
            if (c == null) continue;
            if (c.name == "layout-block-base-container")
            {
                if (c.ClassListContains(Done)) continue;
                c.AddToClassList(Done);
                c.style.backgroundColor = Tile;
                Affiche.Round(c, 0);
                Affiche.Border(c, Affiche.Line, 1);
                c.style.borderTopWidth = 3;
                c.style.borderTopColor = Affiche.Amber;
                if (_tiles++ == 0) Plugin.Log.LogInfo("Skin FM Immersion : première tuile habillée.");
                continue;
            }
            Tiles(c, depth + 1);
        }
    }

    void Fail(Exception e)
    {
        _errors++;
        Plugin.Log.LogWarning($"Skin (habillage) : erreur {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10) { _stopped = true; Plugin.Log.LogError("Skin (habillage) : trop d'erreurs, arrêté."); }
    }
}

/// <summary>Repères dans l'interface de FM27 : son document principal et la recherche d'un élément par son nom.</summary>
internal static class GameUi
{
    static VisualElement? _root;

    internal static VisualElement? Root()
    {
        if (_root != null && _root.panel != null) return _root;
        _root = null;
        var docs = UnityCore::UnityEngine.Object.FindObjectsOfType<UIDocument>();
        if (docs == null) return null;
        foreach (var doc in docs)
        {
            var r = doc == null ? null : doc.rootVisualElement;
            if (r != null && r.name == "MainUIDocument-container") { _root = r; break; }
        }
        return _root;
    }

    internal static VisualElement? Child(VisualElement parent, string name)
    {
        var n = parent.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = parent[i];
            if (c != null && c.name == name) return c;
        }
        return null;
    }

    /// <summary>Premier descendant de ce nom (parcours en profondeur, borné).</summary>
    internal static VisualElement? Find(VisualElement e, string name, int depth)
    {
        if (depth > 40) return null;
        var n = e.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = e[i];
            if (c == null) continue;
            if (c.name == name) return c;
            var f = Find(c, name, depth + 1);
            if (f != null) return f;
        }
        return null;
    }
}
