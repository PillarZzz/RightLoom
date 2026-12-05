using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace RightLoom
{
    internal sealed partial class MainWindow : Window
    {
        private async Task RestartExplorer()
        {
            if (!restartNotice.IsEnabled)
                return;
            restartNotice.IsEnabled = false;
            try
            {
                if (!ModalDialog.Ask(this, look, "重启资源管理器？",
                    "将关闭当前打开的文件夹窗口并由 Windows 重新启动资源管理器；请先完成文件复制或移动。", true))
                    return;

                status.Text = "正在重启资源管理器…";
                await Task.Run(() => classic.RestartExplorer(() => true));
                restartNotice.Visibility = Visibility.Collapsed;
                status.Text = "资源管理器已重启";
            }
            catch (Exception error)
            {
                status.Text = "资源管理器重启未完成";
                ModalDialog.Ask(this, look, status.Text, error.Message, false);
            }
            finally
            {
                restartNotice.IsEnabled = true;
            }
        }

        private void ShowRestart()
        {
            restartNotice.Visibility = Visibility.Visible;
            if (SystemParameters.ClientAreaAnimation)
                restartNotice.BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,
                    TimeSpan.FromMilliseconds(140)));
        }

        private void LiveChanged(LiveMenuItem item, bool hidden)
        {
            var affected = index.Entries.Where(e => (item.TargetClsid != null && e.IsCom &&
                String.Equals(e.Com.Id,item.TargetClsid,StringComparison.OrdinalIgnoreCase)) ||
                (item.RegistryEntry != null && String.Equals(e.Path,item.RegistryEntry.Path,StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var entry in affected)
            {
                if (entry.IsCom)
                    entry.UserBlocked = hidden;
                else if (item.RegistryEntry != null)
                {
                    entry.Hidden = item.RegistryEntry.Hidden;
                    entry.Shift = item.RegistryEntry.Shift;
                    entry.Caption = item.RegistryEntry.Caption;
                    entry.UserKey = item.RegistryEntry.UserKey;
                }
                entry.Changed();
                detail.RefreshEntry(entry);
            }
            cleaner.UpdateRows(affected);
            status.Text = "已更新 · " + item.DisplayName;
        }

        private void JunkChanged(Transaction tx, bool undone)
        {
            if (tx.RegistryOps.Any(o => o.Path == WindowsRegistryGateway.Blocked))
                ShowRestart();
            if (undone)
            {
                notifyShell();
                RefreshScan(null,"已撤销上次清理");
                return;
            }
            var changed = index.Entries.Where(e => tx.RegistryOps.Any(o => String.Equals(e.Path,o.Path,StringComparison.OrdinalIgnoreCase) ||
                (e.IsCom && o.Path == WindowsRegistryGateway.Blocked && String.Equals(e.Com.Id,o.Name,StringComparison.OrdinalIgnoreCase)))).ToList();
            foreach (var e in changed)
            {
                if (e.IsCom)
                    e.UserBlocked = true;
                else
                    e.Hidden = e.UserKey = true;
                e.Changed();
                detail.RefreshEntry(e);
            }
            cleaner.UpdateRows(changed);
            InvalidateLive();
            guard.MarkBlocked(changed,snapshots.LastBlock());
            status.Text = tx.Summary;
        }

        private void SaveBaseline()
        {
            if (snapshots.Load() != null && !ModalDialog.Ask(this, look, "更新菜单基线？",
                "将重新读取五个场景。以后的巡检会与这次保存的状态对比。", true))
                return;
            RefreshScan(() => snapshots.Save(index), "已保存新基线");
        }

        private void Block(List<GuardFinding> findings)
        {
            var selected = findings.Where(f => f.CanBlock).ToList();
            if (selected.Count == 0)
                return;
            if (selected.Count > 1 && !ModalDialog.Ask(this, look, "批量拦截异常项？",
                "将处理 " + selected.Select(f => f.Entry.Path).Distinct().Count() + " 个注册项。同一扩展只屏蔽一次，可在操作历史中整批撤销。", true))
                return;
            MenuIndex inspected = scanner.ScanSelected(selected.Select(f => f.Entry));
            var current = SnapshotGuard.Compare(snapshots.Load(), inspected);
            var matches = current.Where(f => f.CanBlock && selected.Any(s => s.Kind == f.Kind &&
                String.Equals(s.Entry.Path, f.Entry.Path, StringComparison.OrdinalIgnoreCase) &&
                (!f.Entry.IsCom || f.Entry.Com.Id == s.Entry.Com.Id))).ToList();
            if (snapshots.Block(matches) == null)
            {
                status.Text = "所选项已发生变化或无法读取，请重新巡检。";
                return;
            }
            var handled = new HashSet<string>(matches.Select(f => f.Entry.Path), StringComparer.OrdinalIgnoreCase);
            var changed = selected.Where(f => handled.Contains(f.Entry.Path)).SelectMany(f => index.Related(f.Entry)).Distinct().ToList();
            foreach (MenuEntry entry in changed)
            {
                if (entry.IsCom)
                    entry.UserBlocked = true;
                else
                {
                    entry.Hidden = true;
                    entry.UserKey = true;
                }
                entry.Changed();
                detail.RefreshEntry(entry);
            }
            cleaner.UpdateRows(changed);
            InvalidateLive();
            if (changed.Any(e => e.IsCom))
                ShowRestart();
            guard.MarkBlocked(changed, snapshots.LastBlock());
            notifyShell();
            status.Text = "已拦截 " + handled.Count + " 个注册项" +
                (inspected.Unreadable.Count == 0 ? "" : " · " + inspected.Unreadable.Count + " 处无法读取");
        }

        private void RestoreGuard(Transaction tx)
        {
            if (tx != null && store.Undo(tx.TransactionId))
            {
                notifyShell();
                RefreshScan(null, "已撤销巡检拦截");
            }
        }

        private void Undo(Transaction tx)
        {
            if (ModalDialog.Ask(this, look, "撤销这次操作？", tx.Summary, true))
            {
                store.Undo(tx.TransactionId);
                notifyShell();
                RefreshScan(null, "已撤销 · " + tx.Summary);
            }
        }

        private void UndoAll(List<Transaction> active)
        {
            string message = "即将按从新到旧的顺序撤销 " + active.Count + " 笔事务，涉及 " +
                active.Sum(t => t.RegistryOps.Count) + " 项注册表操作。相应的动作配置也会还原。";
            if (ModalDialog.Ask(this, look, "撤销全部生效中的操作？", message, true, "撤销 " + active.Count + " 笔操作"))
            {
                store.UndoAll(active.Select(t => t.TransactionId).ToList());
                notifyShell();
                RefreshScan(null, "已撤销 " + active.Count + " 笔操作");
            }
        }

        private void ExportProfile()
        {
            var dialog = new SaveFileDialog { Title = "导出配置", Filter = "右枢配置包 (*.json)|*.json",
                FileName = "RightLoom-profile.json", DefaultExt = ".json" };
            if (dialog.ShowDialog(this) == true)
            {
                profiles.Export(dialog.FileName);
                status.Text = "已导出配置 · " + dialog.FileName;
            }
        }

        private void ImportProfile()
        {
            var dialog = new OpenFileDialog { Title = "导入配置", Filter = "右枢配置包 (*.json)|*.json" };
            if (dialog.ShowDialog(this) != true)
                return;
            MenuProfile profile = ProfileExporter.Read(dialog.FileName);
            if (ModalDialog.Ask(this, look, "应用迁移配置？", profile.Summary(), true))
            {
                profiles.Import(profile);
                notifyShell();
                RefreshScan(null, "配置已导入，可在操作历史中撤销");
            }
        }

    }
}
