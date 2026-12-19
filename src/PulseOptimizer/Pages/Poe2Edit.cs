using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Poe2;
using Pulse.Ui;
using L = Pulse.Ui.Poe2Look;

namespace Pulse.Pages;

/// <summary>
/// Changing a build: swap skills and supports, add or take out passives (Vanta paths to an added one), change the gear
/// for a slot, and move the level a stage starts at. Changes go on the stage you're looking at, and on the stages
/// after it too unless you say otherwise. They're kept apart from the build (BuildEdits), so "Reset to the guide"
/// brings back the build as it came; the page, the guide over the game and the game's Build Planner follow them.
/// </summary>
public sealed partial class Poe2Page
{
    bool _editing;
    bool _later = true;
    string _editSkill = "", _editPassive = "", _editSupport = "";
    string _editSupportFor;
    string _editSlot;
    bool _resetArmed;

    static BuildEdits Edits => BuildEdits.Read(S.Edits);

    void SaveEdits(BuildEdits e)
    {
        S.Edits = e.Save();
        TweakEngine.Save();
        Poe2Overlay.Update();
        Build();
    }

    /// <summary>The stages a change goes on: this one, and the ones after it when "later stages too" is on.</summary>
    IEnumerable<int> Targets(int stage) => _later ? Enumerable.Range(stage, Math.Max(1, Poe2Service.Stages.Count - stage)) : new[] { stage };

    /// <summary>Changes the skill list of the stages a change goes on (starting from what each shows now).</summary>
    void ChangeSkills(int stage, Action<List<EditSkill>> change)
    {
        var e = Edits;
        var stages = Poe2Service.Stages;
        foreach (var j in Targets(stage))
        {
            var se = e.For(j);
            se.Skills ??= BuildEdits.SkillsOf(stages[j]);
            change(se.Skills);
        }
        SaveEdits(e);
    }

    // ───────── The bar over an edited build ─────────

    UIElement EditBar(int stage)
    {
        var sp = new StackPanel();
        var row = new WrapPanel();
        row.Children.Add(L.Text(Loc.T("Changing your build"), 15, L.Ink, FontWeights.SemiBold).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 18, 6); }));

        var later = new CheckBox { Content = Loc.T("Change the later stages too"), IsChecked = _later, Foreground = L.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 6) };
        later.Click += (_, _) => _later = later.IsChecked == true;
        row.Children.Add(later);

        // The level this stage starts at.
        var st = Poe2Service.Stages[stage];
        var from = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 6) };
        from.Children.Add(L.Text(Loc.T("This stage starts at level"), 13, L.Dim).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 8, 0); }));
        var box = new TextBox { Text = st.From.ToString(), Width = 52, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            FontSize = 13, Background = L.Raised, Foreground = L.Ink, CaretBrush = L.Ink, BorderBrush = L.Line, BorderThickness = new Thickness(1), IsEnabled = stage > 0,
            ToolTip = stage == 0 ? Loc.T("The first stage always starts at level 1") : null };
        void SetFrom()
        {
            if (!int.TryParse(box.Text.Trim(), out var lv) || lv == st.From) return;
            var e = Edits; e.For(stage).From = Math.Clamp(lv, 2, 100); SaveEdits(e);
        }
        box.LostKeyboardFocus += (_, _) => SetFrom();
        box.KeyDown += (_, k) => { if (k.Key == Key.Enter) SetFrom(); };
        from.Children.Add(box);
        row.Children.Add(from);
        sp.Children.Add(row);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var done = L.MainButton(Loc.T("Done"));
        done.Click += (_, _) => { _editing = false; _resetArmed = false; Build(); };
        buttons.Children.Add(done);
        if (Edits.Any)
        {
            var reset = L.QuietButton(_resetArmed ? Loc.T("Click again to reset") : Loc.T("Reset to the guide"));
            reset.Margin = new Thickness(8, 0, 0, 0);
            reset.ToolTip = Loc.T("Takes out all your changes and follows the build as it came");
            reset.Click += (_, _) =>
            {
                if (!_resetArmed) { _resetArmed = true; Build(); return; }
                _resetArmed = false; S.Edits = ""; TweakEngine.Save(); Poe2Overlay.Update(); Build();
            };
            buttons.Children.Add(reset);
        }
        sp.Children.Add(buttons);
        sp.Children.Add(L.Text(Loc.T("The guide over the game follows your changes. Press \"Update in game\" afterwards so the game's Build Planner has them too."), 12, L.Faint, null, true)
            .Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        return L.Panel(sp, new Thickness(24, 16, 24, 16), new Thickness(0, 12, 0, 0));
    }

    // ───────── Skills ─────────

    UIElement SkillsEditor(int stage)
    {
        var sp = new StackPanel();
        sp.Children.Add(Section(Loc.T("Skills")));
        var skills = BuildEdits.SkillsOf(Poe2Service.Stages[stage]);
        foreach (var sk in skills)
        {
            var name = sk.Main.Name;
            var row = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Children.Add(L.Text(name, 14, L.Ink, FontWeights.SemiBold).Also(t => t.VerticalAlignment = VerticalAlignment.Center));
            var remove = Small(Loc.T("Remove"), () => ChangeSkills(stage, list => list.RemoveAll(s => s.Main.Name == name)));
            Grid.SetColumn(remove, 1); top.Children.Add(remove);
            row.Children.Add(top);

            var sups = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var g in sk.Supports)
            {
                var gid = g.Id;
                sups.Children.Add(Chip(g.Name.Replace(" Support", ""), () => ChangeSkills(stage, list => list.FirstOrDefault(s => s.Main.Name == name)?.Supports.RemoveAll(x => x.Id == gid))));
            }
            bool open = _editSupportFor == name;
            sups.Children.Add(Choice(open ? Loc.T("Close") : Loc.T("+ Support"), false, () => { _editSupportFor = open ? null : name; _editSupport = ""; Build(); }));
            row.Children.Add(sups);
            if (open)
            {
                row.Children.Add(Search(Loc.T("Search supports"), _editSupport, v => { _editSupport = v; Build(); }));
                var found = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                foreach (var (id, gname) in BuildMaker.FindGems("support", _editSupport, 18).Where(x => sk.Supports.All(s => s.Id != x.Id)))
                    found.Children.Add(Choice(gname.Replace(" Support", ""), false, () => ChangeSkills(stage, list =>
                    {
                        var s = list.FirstOrDefault(x => x.Main.Name == name);
                        if (s != null && s.Supports.All(x => x.Id != id)) s.Supports.Add(new EditGem { Id = id, Name = gname });
                    })));
                row.Children.Add(found);
            }
            sp.Children.Add(row);
            sp.Children.Add(new Border { Height = 1, Background = L.Line });
        }

        sp.Children.Add(L.Text(Loc.T("Add a skill"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 14, 0, 6)));
        sp.Children.Add(Search(Loc.T("Search skills and spirit gems"), _editSkill, v => { _editSkill = v; Build(); }));
        if (_editSkill.Trim().Length > 0)
        {
            var found = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var (id, gname) in BuildMaker.FindGems("active", _editSkill, 14).Concat(BuildMaker.FindGems("spirit", _editSkill, 6)).Where(x => skills.All(s => s.Main.Id != x.Id)))
                found.Children.Add(Choice(gname, false, () =>
                {
                    _editSkill = "";
                    ChangeSkills(stage, list => { if (list.All(s => s.Main.Id != id)) list.Add(new EditSkill { Main = new EditGem { Id = id, Name = gname } }); });
                }));
            sp.Children.Add(found);
        }
        return L.Panel(sp);
    }

    // ───────── Passives ─────────

    UIElement PassivesEditor(int stage)
    {
        var sp = new StackPanel();
        var stages = Poe2Service.Stages;
        var tree = stages[stage].Tree;
        sp.Children.Add(Section(Loc.T("Passives"), tree == null ? null : Loc.F("{0} points", tree.Nodes.Count)));
        var all = BuildGuide.PassivesOf(tree).Where(p => p.Notable || p.Keystone).ToList();
        var wrap = new WrapPanel();
        foreach (var p in all)
        {
            var id = p.PobId;
            wrap.Children.Add(Chip(p.Name, () =>
            {
                var e = Edits;
                var se = e.For(stage);
                if (!se.AddPassives.Remove(id)) se.RemovePassives.Add(id);
                SaveEdits(e);
            }, p.Keystone || p.Ascendancy.Length > 0 ? L.Gold : L.Ink));
        }
        if (all.Count == 0) sp.Children.Add(L.Text(Loc.T("No notables on this stage's tree yet."), 13, L.Faint));
        sp.Children.Add(wrap);
        sp.Children.Add(L.Text(Loc.T("Taking one out leaves the small passives on the way to it, so the tree stays connected."), 12, L.Faint, null, true).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));

        sp.Children.Add(L.Text(Loc.T("Add a passive"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 14, 0, 6)));
        sp.Children.Add(Search(Loc.T("A name, or what it does (\"life\", \"cast speed\")"), _editPassive, v => { _editPassive = v; Build(); }));
        if (_editPassive.Trim().Length > 0)
        {
            var have = tree?.Nodes.ToHashSet() ?? new HashSet<int>();
            var found = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var build = Poe2Service.Build;
            foreach (var n in BuildMaker.FindPassives(_editPassive, 12).Where(n => !have.Contains(n.Id)))
            {
                var path = BuildMaker.PathFrom(have, n.Id, build?.Class ?? "");
                var cost = path == null ? Loc.T("can't be reached") : Loc.F("{0} points", path.Count);
                var b = Choice(n.Name + "  ·  " + cost, false, () =>
                {
                    _editPassive = "";
                    var e = Edits; var se = e.For(stage);
                    se.RemovePassives.Remove(n.Id);
                    if (!se.AddPassives.Contains(n.Id)) se.AddPassives.Add(n.Id);
                    SaveEdits(e);
                }, n.Stats);
                b.IsEnabled = path != null;
                found.Children.Add(b);
            }
            sp.Children.Add(found);
        }
        return L.Panel(sp);
    }

    // ───────── Gear ─────────

    static readonly string[] GearSlots = { "Weapon 1", "Weapon 2", "Helmet", "Body Armour", "Gloves", "Boots", "Amulet", "Ring 1", "Ring 2", "Belt" };

    UIElement GearEditor(PobBuild build, int stage)
    {
        var sp = new StackPanel();
        sp.Children.Add(Section(Loc.T("Gear"), Loc.T("click a slot to change it")));
        var have = (Poe2Service.Stages[stage].Gear?.Slots ?? new()).Where(x => build.Items.ContainsKey(x.ItemId)).ToDictionary(x => x.Slot, x => build.Items[x.ItemId]);
        foreach (var slot in GearSlots)
        {
            have.TryGetValue(slot, out var item);
            bool open = _editSlot == slot;
            var row = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(94) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(L.Text(Loc.T(slot), 12.5, L.Faint).Also(t => t.Margin = new Thickness(0, 6, 0, 6)));
            var label = item == null ? L.Text(Loc.T("Empty: click to add"), 13, L.Faint)
                : L.Text(item.Unique ? item.Name : item.Base.Length > 0 ? item.Base : item.Name, 13.5, item.Rarity switch { "UNIQUE" => L.Unique, "RARE" => L.Rare, "MAGIC" => L.Magic, _ => L.Ink });
            label.Margin = new Thickness(0, 6, 0, 6);
            Grid.SetColumn(label, 1); row.Children.Add(label);
            row.MouseLeftButtonUp += (_, _) => { _editSlot = open ? null : slot; Build(); };
            sp.Children.Add(row);
            if (open) sp.Children.Add(ItemForm(stage, slot, item));
        }
        return L.Panel(sp);
    }

    UIElement ItemForm(int stage, string slot, PobItem item)
    {
        var sp = new StackPanel { Margin = new Thickness(94, 4, 0, 12) };
        TextBox Field(string text, double h = 34, bool multi = false) => new()
        {
            Text = text, Height = h, FontSize = 13, Padding = new Thickness(8, multi ? 6 : 0, 8, 0), VerticalContentAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center,
            AcceptsReturn = multi, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalScrollBarVisibility = multi ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            Background = L.Raised, Foreground = L.Ink, CaretBrush = L.Ink, BorderBrush = L.Line, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8),
        };
        string rarity = item?.Rarity is { Length: > 0 } r ? r : "RARE";
        var kinds = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var name = Field(item?.Unique == true ? item.Name : "");
        var nameLabel = L.Text(Loc.T("Unique's name"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 0, 0, 4));
        void ShowName() { nameLabel.Visibility = name.Visibility = rarity == "UNIQUE" ? Visibility.Visible : Visibility.Collapsed; }
        foreach (var (k, text) in new[] { ("NORMAL", Loc.T("Normal")), ("MAGIC", Loc.T("Magic")), ("RARE", Loc.T("Rare")), ("UNIQUE", Loc.T("Unique")) })
        {
            var rb = new RadioButton { Content = text, GroupName = "rarity" + slot, IsChecked = rarity == k, Foreground = L.Dim, Margin = new Thickness(0, 0, 14, 0) };
            rb.Checked += (_, _) => { rarity = k; ShowName(); };
            kinds.Children.Add(rb);
        }
        sp.Children.Add(kinds);
        sp.Children.Add(nameLabel); sp.Children.Add(name);
        ShowName();
        sp.Children.Add(L.Text(Loc.T("Base item (like \"Scout's Vest\")"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 0, 0, 4)));
        var bas = Field(item?.Base ?? "");
        sp.Children.Add(bas);
        sp.Children.Add(L.Text(Loc.T("Mods to look for, one per line"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 0, 0, 4)));
        var mods = Field(string.Join(Environment.NewLine, item?.Mods ?? new()), 96, true);
        sp.Children.Add(mods);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var save = L.MainButton(Loc.T("Save"));
        save.Click += (_, _) =>
        {
            var e = Edits;
            var edit = new EditItem
            {
                Rarity = rarity, Name = rarity == "UNIQUE" ? name.Text.Trim() : "", Base = bas.Text.Trim(),
                Mods = mods.Text.Split('\n').Select(m => m.Trim()).Where(m => m.Length > 0).ToList(),
            };
            if (edit.Name.Length == 0 && edit.Base.Length == 0) return;
            foreach (var j in Targets(stage)) e.For(j).Gear[slot] = edit;
            _editSlot = null;
            SaveEdits(e);
        };
        buttons.Children.Add(save);
        if (item != null)
        {
            var clear = L.QuietButton(Loc.T("Leave this slot empty"));
            clear.Margin = new Thickness(8, 0, 0, 0);
            clear.Click += (_, _) => { var e = Edits; foreach (var j in Targets(stage)) e.For(j).Gear[slot] = new EditItem { Removed = true }; _editSlot = null; SaveEdits(e); };
            buttons.Children.Add(clear);
        }
        var cancel = L.QuietButton(Loc.T("Cancel"));
        cancel.Margin = new Thickness(8, 0, 0, 0);
        cancel.Click += (_, _) => { _editSlot = null; Build(); };
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);
        return sp;
    }

    // ───────── Small parts ─────────

    /// <summary>A name with a cross: click it to take it out.</summary>
    Border Chip(string text, Action remove, Brush ink = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(L.Text(text, 12.5, ink ?? L.Ink).Also(t => t.VerticalAlignment = VerticalAlignment.Center));
        sp.Children.Add(new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 9, Foreground = L.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) });
        var b = new Border { Child = sp, CornerRadius = new CornerRadius(14), Padding = new Thickness(11, 5, 9, 6), Margin = new Thickness(0, 0, 6, 6),
            Background = L.Chip, BorderBrush = L.ChipLine, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = Loc.F("Take out {0}", text) };
        b.MouseEnter += (_, _) => b.BorderBrush = L.Warn;
        b.MouseLeave += (_, _) => b.BorderBrush = L.ChipLine;
        b.MouseLeftButtonUp += (_, _) => remove();
        return b;
    }

    Button Small(string text, Action click)
    {
        var b = L.QuietButton(text);
        b.Padding = new Thickness(10, 3, 10, 3); b.MinHeight = 0; b.FontSize = 12;
        b.Click += (_, _) => click();
        return b;
    }
}
