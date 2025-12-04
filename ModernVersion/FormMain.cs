using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading; 
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Reflection; 
using System.Net.Http;
using System.Text.Json;
using System.Runtime.InteropServices;
using TacticalOpsQuickJoin.Properties;

namespace TacticalOpsQuickJoin
{
    public partial class FormMain : Form
    {

        public List<MasterServer.MasterServerInfo> masterServers = new List<MasterServer.MasterServerInfo>();
        private List<ServerData> servers = new List<ServerData>();

        private SemaphoreSlim pingSemaphore = new SemaphoreSlim(100);
        private List<MapData> _mapList = new List<MapData>();
        private Form _mapPreviewWindow = null;
        private CancellationTokenSource _hoverTokenSource = null;

        public FormMain()
        {

            InitializeComponent();

            this.MinimizeBox = true;
            this.MaximizeBox = false;

            EnableDoubleBuffering(serverListView);
            EnableDoubleBuffering(playerListView);
            EnableDoubleBuffering(serverSettingsView);

            // Configure dark mode menu styling
            if (Controls.Find("menuStrip1", true).FirstOrDefault() is MenuStrip menuStrip)
            {
                menuStrip.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColorTable());
                menuStrip.BackColor = Color.FromArgb(32, 32, 32);
                menuStrip.ForeColor = Color.WhiteSmoke;
                SetMenuColors(menuStrip.Items);
            }

            // Add ping column if needed
            if (serverListView.Columns.Count == 4)
            {
                serverListView.Columns.Add("PingColumn", "Ping");
                serverListView.Columns[4].DisplayIndex = 3;
            }

            ApplyCleanStyle(serverListView);
            ApplyCleanStyle(playerListView);
            ApplyCleanStyle(serverSettingsView);
            
            this.BackColor = Color.FromArgb(32, 32, 32); 
            this.ForeColor = Color.WhiteSmoke;

            LoadMapData();
            this.serverListView.CellMouseEnter += serverListView_CellMouseEnter;
            this.serverListView.CellMouseLeave += serverListView_CellMouseLeave;

            // Configure column widths
            if (serverListView.Columns.Count >= 5)
            {
                serverListView.Columns[0].Width = 240;
                serverListView.Columns[1].Width = 130;
                serverListView.Columns[2].Width = 100;
                serverListView.Columns[4].Width = 50;
                serverListView.Columns[3].Width = 60;
            }

            // Configure column data types for sorting
            playerListScoreColumn.ValueType = typeof(Int32);
            playerListKillsColumn.ValueType = typeof(Int32);
            playerListDeathColumn.ValueType = typeof(Int32);
            playerListPingColumn.ValueType = typeof(Int32);
            playerListTeamColumn.ValueType = typeof(Int32);

            closeOnJoinToolStripMenuItem.Checked = Settings.Default.closeOnJoin;
            
            LoadMasterServersFromSettings();

            lblNoResponse.Hide();
            lblNoPlayers.Hide();
            lblWaitingForResponse.Hide();
            
            // Configure status label colors
            lblNoResponse.ForeColor = Color.LightCoral;
            lblNoPlayers.ForeColor = Color.WhiteSmoke;
            lblWaitingForResponse.ForeColor = Color.LightSkyBlue;
            lblDownloadState.ForeColor = Color.WhiteSmoke;
            
            // Configure join button styling
            btnJoinServer.BackColor = Color.FromArgb(50, 50, 50);
            btnJoinServer.ForeColor = Color.WhiteSmoke;
            btnJoinServer.FlatStyle = FlatStyle.Flat;
            btnJoinServer.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 70);
            btnJoinServer.FlatAppearance.BorderSize = 1;
        }

        // Load map data with online/local fallback
        private async void LoadMapData()
        {
            string mapJsonUrl = "https://raw.githubusercontent.com/InSource/TO-ServerStats/main/misc/maps/custom_maps.json";
            string localJsonPath = Path.Combine(Application.StartupPath, "maps.json");

            System.Diagnostics.Debug.WriteLine($"DEBUG: Starting LoadMapData, trying URL: {mapJsonUrl}");

            // Try online source first
            using (var client = new HttpClient())
            {
                try
                {
                    client.Timeout = TimeSpan.FromSeconds(15); 
                    
                    string jsonString = await client.GetStringAsync(mapJsonUrl);
                    
                    _mapList = JsonSerializer.Deserialize<List<MapData>>(jsonString, 
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    
                    System.Diagnostics.Debug.WriteLine($"DEBUG: Successfully loaded {_mapList.Count} maps from online JSON");
                    if (_mapList.Count > 0)
                    {
                        System.Diagnostics.Debug.WriteLine($"DEBUG: First map: {_mapList[0].Name} -> {_mapList[0].PreviewBig}");
                    }
                    return;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"DEBUG: Online JSON failed: {ex.Message}");
                    // Fall back to local file
                }
            }

            // Load local file if available
            if (File.Exists(localJsonPath))
            {
                try
                {
                    string localJsonString = File.ReadAllText(localJsonPath);
                    _mapList = JsonSerializer.Deserialize<List<MapData>>(localJsonString, 
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    
                    // Set placeholder for local test data
                    foreach (var map in _mapList)
                    {
                        if (string.IsNullOrEmpty(map.PreviewBig) || map.PreviewBig.StartsWith("https://example.com"))
                        {
                            map.PreviewBig = "LOCAL_IMAGE";
                        }
                    }
                    return;
                }
                catch
                {
                    // Continue to test data fallback
                }
            }

            // Create test data as final fallback
            _mapList = new List<MapData>();
            var testMaps = new[]
            {
                "TO-Deck16][", "AoT Italy", "CoLD {X@C}", "TO-IcyFort", "Deadly Drought", 
                "WinterRansom", "TO-Blaze-Of-Glory", "CIA", "TO-Conundrum"
            };
            
            foreach (var name in testMaps)
            {
                _mapList.Add(new MapData { Name = name, PreviewBig = "LOCAL_IMAGE" });
            }
        }
        
        // Handle map preview on hover
        private void serverListView_CellMouseEnter(object sender, DataGridViewCellEventArgs e)
        {
            System.Diagnostics.Debug.WriteLine($"DEBUG: CellMouseEnter - Row: {e.RowIndex}, Col: {e.ColumnIndex}, MapCount: {_mapList.Count}");
            
            // Only show preview for map column with available data
            if (e.RowIndex < 0 || e.ColumnIndex != 1 || _mapList.Count == 0) 
            {
                return;
            }
            
            // Extract map name from cell
            string mapName = serverListView.Rows[e.RowIndex].Cells[e.ColumnIndex].Value?.ToString();
            if (string.IsNullOrEmpty(mapName)) 
            {
                return;
            }
            
            System.Diagnostics.Debug.WriteLine($"DEBUG: Looking for map: '{mapName}'");

            // Find matching map data using multiple strategies
            var mapData = _mapList.FirstOrDefault(m => m.Name.Equals(mapName, StringComparison.OrdinalIgnoreCase));
            
            if (mapData == null)
            {
                // Try without prefix
                string cleanMapName = mapName.StartsWith("TO-", StringComparison.OrdinalIgnoreCase) ? mapName.Substring(3) : mapName;
                mapData = _mapList.FirstOrDefault(m => m.Name.EndsWith(cleanMapName, StringComparison.OrdinalIgnoreCase));
            }
            
            if (mapData == null)
            {
                // Try partial matching
                mapData = _mapList.FirstOrDefault(m => m.Name.Contains(mapName, StringComparison.OrdinalIgnoreCase) || 
                                                      mapName.Contains(m.Name, StringComparison.OrdinalIgnoreCase));
            }
            
            if (mapData == null)
            {
                // Try fuzzy matching without prefixes
                string[] commonPrefixes = { "TO-", "CTF-", "DM-", "AS-" };
                string baseMapName = mapName;
                foreach (var prefix in commonPrefixes)
                {
                    if (baseMapName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        baseMapName = baseMapName.Substring(prefix.Length);
                        break;
                    }
                }
                mapData = _mapList.FirstOrDefault(m => m.Name.Contains(baseMapName, StringComparison.OrdinalIgnoreCase));
            }
            
            if (mapData == null || string.IsNullOrEmpty(mapData.PreviewBig)) 
            {
                return;
            }

            // Cancel previous hover task
            _hoverTokenSource?.Cancel();
            _hoverTokenSource?.Dispose();
            _hoverTokenSource = new CancellationTokenSource();
            
            Task.Run(async () =>
            {
                try
                {
                    // Delay to prevent flashing
                    await Task.Delay(300, _hoverTokenSource.Token); 
                    
                    // Show preview on UI thread if not canceled
                    if (!_hoverTokenSource.Token.IsCancellationRequested)
                    {
                        this.BeginInvoke((System.Windows.Forms.MethodInvoker)delegate
                        {
                            ShowMapPreview(mapData.PreviewBig, mapData.Name);
                        });
                    }
                }
                catch (TaskCanceledException)
                {
                    // Task canceled
                }
            }, _hoverTokenSource.Token);
        }
        
        private void serverListView_CellMouseLeave(object sender, DataGridViewCellEventArgs e)
        {
            // Cancel hover and close preview
            _hoverTokenSource?.Cancel();
            _hoverTokenSource?.Dispose();
            _hoverTokenSource = null;

            if (_mapPreviewWindow != null)
            {
                _mapPreviewWindow.Close();
                _mapPreviewWindow.Dispose();
                _mapPreviewWindow = null;
            }
        }

        private async void ShowMapPreview(string imageUrl, string mapName = "")
        {
            if (_mapPreviewWindow != null) return;

            try
            {
                // Create preview window
                _mapPreviewWindow = new Form
                {
                    FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    ShowInTaskbar = false,
                    BackColor = Color.Black,
                    Size = new Size(400, 300),
                    TopMost = true
                };
                
                // Position near cursor
                Point cursor = Cursor.Position;
                _mapPreviewWindow.Location = new Point(cursor.X + 20, cursor.Y + 20);

                if (imageUrl == "LOCAL_IMAGE")
                {
                    // Show placeholder for local test
                    var label = new Label
                    {
                        Text = $"MAP PREVIEW\n\n{mapName}\n\n" + 
                               "Screenshot would\n" +
                               "be displayed here",
                        Dock = DockStyle.Fill,
                        TextAlign = ContentAlignment.MiddleCenter,
                        ForeColor = Color.WhiteSmoke,
                        BackColor = Color.FromArgb(64, 64, 64),
                        Font = new Font("Segoe UI", 11, FontStyle.Bold)
                    };
                    _mapPreviewWindow.Controls.Add(label);
                    _mapPreviewWindow.Show();
                }
                else
                {
                    var pictureBox = new PictureBox
                    {
                        Dock = DockStyle.Fill,
                        SizeMode = PictureBoxSizeMode.Zoom,
                        BackColor = Color.FromArgb(32, 32, 32)
                    };
                    _mapPreviewWindow.Controls.Add(pictureBox);
                    _mapPreviewWindow.Show();

                    // Download and display image
                    using (var client = new HttpClient())
                    {
                        client.Timeout = TimeSpan.FromSeconds(5);
                        using (var stream = await client.GetStreamAsync(imageUrl))
                        {
                            pictureBox.Image = Image.FromStream(stream);
                        }
                    }
                }
            }
            catch
            {
                _mapPreviewWindow?.Close();
                _mapPreviewWindow?.Dispose();
                _mapPreviewWindow = null;
            }
        }
        
        // Configure menu colors recursively
        private void SetMenuColors(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                item.ForeColor = Color.WhiteSmoke;
                
                if (item is ToolStripMenuItem dropDownItem)
                {
                    // Handle dropdown items
                    SetMenuColors(dropDownItem.DropDownItems);
                }
            }
        }

        private void ApplyCleanStyle(DataGridView grid)
        {
            // Define color scheme
            Color headerBackColor = Color.FromArgb(70, 70, 70); 
            Color accentColor = Color.FromArgb(100, 80, 30);
            grid.BorderStyle = BorderStyle.None;
            grid.BackgroundColor = Color.FromArgb(32, 32, 32);
            grid.GridColor = Color.FromArgb(60, 60, 60);
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;

            // Configure header styling
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            
            grid.ColumnHeadersDefaultCellStyle.BackColor = headerBackColor; 
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.WhiteSmoke;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 10, FontStyle.Bold); 
            grid.ColumnHeadersHeight = 40;
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

            // Configure header selection colors
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = headerBackColor; 
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.WhiteSmoke;
            
            // Configure row styling
            grid.DefaultCellStyle.BackColor = Color.FromArgb(32, 32, 32); 
            grid.DefaultCellStyle.ForeColor = Color.WhiteSmoke;
            grid.DefaultCellStyle.Font = new Font("Segoe UI", 9, FontStyle.Regular);
            
            // Set selection colors
            grid.DefaultCellStyle.SelectionBackColor = accentColor; 
            grid.DefaultCellStyle.SelectionForeColor = Color.White;
            
            grid.RowTemplate.Height = 28;
            
            // Configure alternating row colors
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(40, 40, 40); 
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = accentColor;
            
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        }

        private void EnableDoubleBuffering(Control control)
        {
            // Enable double buffering
            typeof(Control).InvokeMember("DoubleBuffered", 
                BindingFlags.SetProperty | BindingFlags.Instance | BindingFlags.NonPublic, 
                null, control, new object[] { true });
        }

        private void LoadMasterServersFromSettings()
        {
            string serverInputList = Settings.Default.masterservers;
            if (string.IsNullOrWhiteSpace(serverInputList)) return;

            using (StringReader sr = new StringReader(serverInputList))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string[] parts = line.Split(':');
                    if (parts.Length == 2)
                    {
                        masterServers.Add(new MasterServer.MasterServerInfo
                        {
                            Address = parts[0],
                            Port = Convert.ToInt16(parts[1])
                        });
                    }
                }
            }
        }

        private async void Form1_Load(object sender, EventArgs e)
        {
            await RefreshServerListAsync();
        }

        // Manual refresh handler
        private async void btnRefresh_Click(object sender, EventArgs e)
        {
            Enabled = false; 
            try
            {
                await RefreshServerListAsync();
            }
            finally
            {
                Enabled = true;
            }
        }

        private async Task RefreshServerListAsync()
        {
            lblDownloadState.Text = "Contacting master servers...";
            serverListView.Rows.Clear();
            servers.Clear();

            var allIPs = new HashSet<string>();
            var downloadTasks = masterServers.Select(ms => MasterServer.DownloadServerListAsync(ms)).ToList();
            var responses = await Task.WhenAll(downloadTasks);

            foreach (var response in responses)
            {
                if (response.errorCode == 0 && response.serverList != null)
                {
                    foreach (var ip in response.serverList) allIPs.Add(ip);
                }
            }

            lblDownloadState.Text = $"{allIPs.Count} servers found. Querying details...";
            
            var pingTasks = new List<Task>();
            int index = 0;
            foreach (var ip in allIPs)
            {
                int currentIndex = index; 
                pingTasks.Add(QueryServerInfoAndAddToList(currentIndex, ip));
                index++;
            }

            await Task.WhenAll(pingTasks);
            
            if (serverListView.Rows.Count == 0 && allIPs.Count > 0)
                lblDownloadState.Text = "Done. No active Tactical Ops servers found.";
            else
                lblDownloadState.Text = $"Done. {serverListView.Rows.Count} servers online.";

            // Auto-select first server
            if (serverListView.Rows.Count > 0)
            {
                this.Invoke((System.Windows.Forms.MethodInvoker)delegate
                {
                    serverListView.Rows[0].Selected = true;
                    // Load server details immediately
                    serverListView_SelectionChanged(serverListView, EventArgs.Empty);
                });
            }
        }

        private async Task QueryServerInfoAndAddToList(int id, string ipStr)
        {
            // Limit concurrent requests
            await pingSemaphore.WaitAsync();
            try
            {
                string[] parts = ipStr.Split(':');
                string ipAddress = parts[0];
                int port = int.Parse(parts[1]);

                ServerData serverData = new ServerData(id, ipStr);
                byte[] data = Encoding.UTF8.GetBytes(@"\info\");

                using (var udp = new UdpClient())
                {
                    udp.Connect(ipAddress, port);

                    Stopwatch sw = Stopwatch.StartNew();
                    
                    await udp.SendAsync(data, data.Length);

                    var receiveTask = udp.ReceiveAsync();
                    var timeoutTask = Task.Delay(2000);

                    var completedTask = await Task.WhenAny(receiveTask, timeoutTask);
                    
                    sw.Stop();
                    // Calculate ping time
                    int ping = Math.Max(1, (int)sw.ElapsedMilliseconds);

                    if (completedTask == receiveTask)
                    {
                        var result = await receiveTask;
                        string response = Encoding.UTF8.GetString(result.Buffer);
                        
                        serverData.SetInfo(response);
                        serverData.Ping = ping; 

                        if (serverData.IsTO220 || serverData.IsTO340 || serverData.IsTO350)
                        {
                            if (serverListView.InvokeRequired)
                            {
                                serverListView.Invoke((System.Windows.Forms.MethodInvoker)delegate
                                {
                                    servers.Add(serverData);
                                    AddServerToGrid(serverData);
                                });
                            }
                            else
                            {
                                servers.Add(serverData);
                                AddServerToGrid(serverData);
                            }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                pingSemaphore.Release();
            }
        }

        private void AddServerToGrid(ServerData serverData)
        {
            string name = serverData.ServerName;
            string map = serverData.GetProperty("maptitle");
            

            // Format player count display
            int realPlayers = Math.Max(0, serverData.NumPlayers - serverData.BotCount);
            string totalPlayers;

            if (serverData.BotCount > 0)
            {
                totalPlayers = $"{realPlayers} (+{serverData.BotCount} Bots) / {serverData.MaxPlayers}";
            }
            else
            {
                totalPlayers = $"{serverData.NumPlayers} / {serverData.MaxPlayers}";
            }
            
            string version = serverData.GetProperty("gametype");
            int ping = serverData.Ping;

            DataGridViewRow newRow = new DataGridViewRow();
            newRow.CreateCells(serverListView, name, map, totalPlayers, version, ping);
            newRow.Tag = serverData.Id;
            
            // Set ping color based on latency
            Color pingColor;
            
            if (ping <= 50)
            {
                pingColor = Color.FromArgb(40, 90, 40);
            }
            else if (ping <= 100)
            {
                pingColor = Color.FromArgb(100, 100, 40);
            }
            else if (ping <= 250)
            {
                pingColor = Color.FromArgb(120, 70, 30);
            }
            else if (ping == 999)
            {
                 pingColor = Color.FromArgb(50, 50, 50);
            }
            else
            {
                pingColor = Color.FromArgb(100, 40, 40);
            }
            
            // Apply ping colors
            newRow.Cells[4].Style.BackColor = pingColor;
            newRow.Cells[4].Style.SelectionBackColor = pingColor;
            newRow.Cells[4].Style.ForeColor = Color.WhiteSmoke;
            
            serverListView.Rows.Add(newRow);

            // Sort by player count
            serverListView.Sort(serverListPlayersColumn, ListSortDirection.Descending);
        }

        private async void serverListView_SelectionChanged(object sender, EventArgs e)
        {
            // Prevent crashes with null checks
            if (serverListView.SelectedRows.Count == 0 || serverSettingsView == null || serverSettingsView.Parent == null) 
            {
                return;
            }

            // Clean up settings panel
            Control settingsContainer = this.serverSettingsView.Parent;
            
            // Remove old panels
            settingsContainer.Controls.OfType<FlowLayoutPanel>().ToList().ForEach(c => settingsContainer.Controls.Remove(c));
            
            // Ensure join button visibility
            btnJoinServer.BringToFront(); 

            // Configure status labels
            playerListView.Rows.Clear();
            lblNoPlayers.Hide();
            lblNoResponse.Hide();
            lblWaitingForResponse.Show();

            try
            {
                int index = (int)serverListView.SelectedRows[0].Tag;
                ServerData selectedServer = servers.FirstOrDefault(s => s.Id == index);

                if (selectedServer != null)
                {
                    selectedServer.ClearPlayerList();
                    await GetServerDetailsAsync(selectedServer);
                }
            }
            catch
            {
                lblNoResponse.Show();
                lblWaitingForResponse.Hide();
            }
        }

        private async Task GetServerDetailsAsync(ServerData serverData)
        {
            bool receivedData = false;
            try
            {
                string ip = serverData.ServerIP;
                int port = serverData.ServerPort;

                using (var udp = new UdpClient())
                {
                    udp.Connect(ip, port);
                    udp.Client.ReceiveTimeout = 2000;

                    byte[] dataStatus = Encoding.UTF8.GetBytes(@"\status\");
                    await udp.SendAsync(dataStatus, dataStatus.Length);
                    
                    var result = await udp.ReceiveAsync();
                    receivedData = true;
                    string statusResponse = Encoding.UTF8.GetString(result.Buffer);
                    serverData.UpdateInfo(statusResponse);

                    byte[] dataPlayers = Encoding.UTF8.GetBytes(@"\players\");
                    await udp.SendAsync(dataPlayers, dataPlayers.Length);

                    var receiveTask = udp.ReceiveAsync();
                    if (await Task.WhenAny(receiveTask, Task.Delay(1500)) == receiveTask)
                    {
                         var playerResult = await receiveTask;
                         string playerResponse = Encoding.UTF8.GetString(playerResult.Buffer);
                         serverData.UpdateInfo(playerResponse);
                    }
                    
                    UpdateStatusInfoUI(serverData);
                    lblWaitingForResponse.Hide();
                }
            }
            catch
            {
                if (!receivedData)
                {
                    lblWaitingForResponse.Hide();
                    lblNoResponse.Show();
                }
                // If data was received but player query failed, show settings anyway
                else
                {
                    UpdateStatusInfoUI(serverData);
                    lblWaitingForResponse.Hide();
                }
            }
        }

        // Display server settings
        private void UpdateStatusInfoUI(ServerData serverData)
        {
            // Define server settings
            Dictionary<string, string> serverSettings = new Dictionary<string, string>();
            serverSettings["Admin Name"] = serverData.GetProperty("adminname");
            serverSettings["Admin Email"] = serverData.GetProperty("adminemail");
            serverSettings["TOST Version"] = serverData.GetProperty("tostversion");
            serverSettings["ESE Version"] = serverData.GetProperty("protection");
            serverSettings["ESE Mode"] = serverData.GetProperty("esemode");
            serverSettings["Password"] = serverData.GetProperty("password");
            serverSettings["Time Limit"] = serverData.GetProperty("timelimit");
            serverSettings["Min Players"] = serverData.GetProperty("minplayers");
            serverSettings["Friendly Fire"] = serverData.GetProperty("friendlyfire");
            serverSettings["Explosion FF"] = serverData.GetProperty("explositionff");

            // Create settings display panel
            Control settingsContainer = this.serverSettingsView.Parent;
            if (settingsContainer == null) return;

            // Create FlowLayoutPanel
            FlowLayoutPanel settingsFlowPanel = new FlowLayoutPanel();
            settingsFlowPanel.Dock = DockStyle.Fill;
            settingsFlowPanel.AutoScroll = true;
            settingsFlowPanel.FlowDirection = FlowDirection.TopDown;
            settingsFlowPanel.WrapContents = false;
            // Add padding for button
            settingsFlowPanel.Padding = new Padding(5, 5, 5, btnJoinServer.Height + 5); 
            settingsFlowPanel.BackColor = Color.FromArgb(32, 32, 32); 
            
            settingsContainer.Controls.Add(settingsFlowPanel);
            settingsFlowPanel.BringToFront();

            // Create setting labels
            Font monoFont = new Font("Consolas", 10, FontStyle.Regular); 

            // Add header label
            Label headerLabel = new Label();
            headerLabel.Text = "SERVER SETTINGS:";
            headerLabel.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            headerLabel.ForeColor = Color.WhiteSmoke;
            headerLabel.Padding = new Padding(0, 0, 0, 8);
            headerLabel.AutoSize = true;
            settingsFlowPanel.Controls.Add(headerLabel);


            foreach (KeyValuePair<string, string> setting in serverSettings)
            {
                Label settingLabel = new Label();
                // Use monospace for alignment
                settingLabel.Text = $"{setting.Key.PadRight(18, ' ')}: {setting.Value}"; 
                settingLabel.AutoSize = true;
                settingLabel.ForeColor = Color.WhiteSmoke;
                settingLabel.Font = monoFont;
                settingsFlowPanel.Controls.Add(settingLabel);
            }
            
            // Update player list
            playerListView.Rows.Clear();
            if (serverData.NumPlayers == 0) lblNoPlayers.Show();
            else lblNoPlayers.Hide();

            for (int i = 0; i < 64; i++)
            {
                string pName = serverData.GetProperty("player_" + i);
                if (string.IsNullOrEmpty(pName)) continue;

                int score = 0, kills = 0, deaths = 0, ping = 0, team = 255;
                int.TryParse(serverData.GetProperty("score_" + i), out score);
                int.TryParse(serverData.GetProperty("frags_" + i), out kills);
                int.TryParse(serverData.GetProperty("deaths_" + i), out deaths);
                int.TryParse(serverData.GetProperty("ping_" + i), out ping);
                int.TryParse(serverData.GetProperty("team_" + i), out team);

                DataGridViewRow row = new DataGridViewRow();
                string displayName = (ping == 0) ? pName + " (Bot)" : pName;
                
                row.CreateCells(playerListView, displayName, score, kills, deaths, ping, team);
                
                // Apply team colors
                Color teamColor = (team == 0) ? Color.FromArgb(180, 50, 50) : Color.FromArgb(50, 50, 180); 
                if(team > 1) teamColor = Color.FromArgb(40, 40, 40); 

                foreach (DataGridViewCell cell in row.Cells)
                {
                    if (ping == 0)
                    {
                        cell.Style.BackColor = Color.FromArgb(60, 60, 60);
                        cell.Style.ForeColor = Color.DarkGray;
                    }
                    else
                    {
                        cell.Style.BackColor = teamColor;
                        cell.Style.ForeColor = Color.WhiteSmoke;
                    }
                    // Match selection colors to background
                    cell.Style.SelectionBackColor = cell.Style.BackColor;
                    cell.Style.SelectionForeColor = cell.Style.ForeColor;
                }
                playerListView.Rows.Add(row);
            }
            
            // Sort by team and score
            playerListView.Sort(playerListScoreColumn, ListSortDirection.Descending); 
            playerListView.Sort(playerListTeamColumn, ListSortDirection.Descending);
        }

        private void btnJoinServer_Click(object sender, EventArgs e)
        {
            if (serverListView.CurrentRow == null) return;

            int index = (int)serverListView.CurrentRow.Tag;
            ServerData server = servers.FirstOrDefault(s => s.Id == index);
            if (server == null) return;

            string serverAddress = $"{server.ServerIP}:{server.GetProperty("hostport")}";
            string version = "";

            if (server.IsTO340) { version = "3.4"; }
            else if (server.IsTO350) { version = "3.5"; }
            else if (server.IsTO220) { version = "2.2"; }

            LaunchGame(version, serverAddress);

            if (Settings.Default.closeOnJoin) Close();
        }

        private void LaunchGame(string version, string args = "")
        {
            string settingsPropertyName;
            
            if (version == "2.2") { settingsPropertyName = "to220path"; }
            else if (version == "3.4") { settingsPropertyName = "to340path"; }
            else if (version == "3.5") { settingsPropertyName = "to350path"; }
            else { return; } 

            string finalPath = (string)Settings.Default[settingsPropertyName];

            if (string.IsNullOrEmpty(finalPath) || !File.Exists(finalPath))
            {
                DialogResult result = MessageBox.Show(
                    $"Tactical Ops {version} executable not found.\n\nLocate the executable file (TacticalOps.exe or UT.exe)?", 
                    $"Locate Tactical Ops {version}", 
                    MessageBoxButtons.YesNo, 
                    MessageBoxIcon.Question
                );

                if (result == DialogResult.Yes)
                {
                    using (OpenFileDialog openDialog = new OpenFileDialog())
                    {
                        openDialog.Title = $"Select Tactical Ops {version} Executable (TacticalOps.exe or UT.exe)";
                        openDialog.Filter = "Tactical Ops Executable (*.exe)|TacticalOps.exe;UT.exe|All Files (*.*)|*.*";
                        
                        if (openDialog.ShowDialog() == DialogResult.OK)
                        {
                            finalPath = openDialog.FileName;
                            
                            Settings.Default[settingsPropertyName] = finalPath;
                            Settings.Default.Save();
                        }
                        else
                        {
                            return;
                        }
                    }
                }
                else
                {
                    return;
                }
            }

            if (!string.IsNullOrEmpty(finalPath) && File.Exists(finalPath))
            {
                try 
                {
                    Process.Start(finalPath, args);
                }
                catch(Exception ex)
                {
                    MessageBox.Show("Could not start game: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
        
        // Event handlers
        
        private void setTacticalOps22PathToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (openTO220Dialog.ShowDialog() == DialogResult.OK)
            {
                Settings.Default.to220path = openTO220Dialog.FileName;
                Settings.Default.Save();
            }
        }

        private void setTacticalOps34PathToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (openTO340Dialog.ShowDialog() == DialogResult.OK)
            {
                Settings.Default.to340path = openTO340Dialog.FileName;
                Settings.Default.Save();
            }
        }

        private void setTacticalOps35PathToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (openTO350Dialog.ShowDialog() == DialogResult.OK)
            {
                Settings.Default.to350path = openTO350Dialog.FileName;
                Settings.Default.Save();
            }
        }
        
        private async void masterserversToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (FormMasterServers msForm = new FormMasterServers())
            {
                msForm.ShowDialog(this); 
            }
            await RefreshServerListAsync();
        }

        private void launchTacticalOps22ToolStripMenuItem_Click(object sender, EventArgs e) => LaunchGame("2.2");
        private void launchTacticalOps34ToolStripMenuItem_Click(object sender, EventArgs e) => LaunchGame("3.4");
        private void launchTacticalOps35ToolStripMenuItem_Click(object sender, EventArgs e) => LaunchGame("3.5");

        private void closeOnJoinToolStripMenuItem_Click(object sender, EventArgs e)
        {
            closeOnJoinToolStripMenuItem.Checked = !closeOnJoinToolStripMenuItem.Checked;
            Settings.Default.closeOnJoin = closeOnJoinToolStripMenuItem.Checked;
            Settings.Default.Save();
        }
        
        private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using(FormAbout dlg = new FormAbout()) 
            { 
                dlg.StartPosition = FormStartPosition.CenterParent; 
                dlg.ShowDialog(this); 
            }
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Close();
        }

        // Data grid event handlers

        private void serverListView_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
            {
                serverListView.CurrentCell = serverListView[e.ColumnIndex, e.RowIndex];
                serverListView.Rows[e.RowIndex].Selected = true;
                contextMenuStrip.Show(Cursor.Position);
            }
        }

        private void copyIPToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (serverListView.CurrentRow == null) return;
            int index = (int)serverListView.CurrentRow.Tag;
            var server = servers.FirstOrDefault(s => s.Id == index);
            if(server != null) Clipboard.SetText($"unreal://{server.ServerIP}:{server.GetProperty("hostport")}");
        }

        private void serverListView_ColumnHeaderMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            DataGridViewColumn newColumn = serverListView.Columns[e.ColumnIndex];
            ListSortDirection direction;
            if (serverListView.SortedColumn == newColumn && serverListView.SortOrder == SortOrder.Ascending)
                direction = ListSortDirection.Descending;
            else
                direction = ListSortDirection.Ascending;
            serverListView.Sort(newColumn, direction);
        }

        private void serverListView_SortCompare(object sender, DataGridViewSortCompareEventArgs e)
        {
            int id1 = (int)serverListView.Rows[e.RowIndex1].Tag;
            int id2 = (int)serverListView.Rows[e.RowIndex2].Tag;

            var s1 = servers.FirstOrDefault(s => s.Id == id1);
            var s2 = servers.FirstOrDefault(s => s.Id == id2);

            if (s1 != null && s2 != null)
            {
                int result = 0;
                if (e.Column.Index == 2) // Players
                {
                    int real1 = Math.Max(0, s1.NumPlayers - s1.BotCount);
                    int real2 = Math.Max(0, s2.NumPlayers - s2.BotCount);
                    
                    // Sort by player count descending
                    result = real1.CompareTo(real2);
                    
                    // Tie-breaker by max players
                    if (result == 0) result = s1.MaxPlayers.CompareTo(s2.MaxPlayers);
                }
                else if (e.Column.Name == "PingColumn") // Ping
                {
                    result = s1.Ping.CompareTo(s2.Ping);
                }
                else
                {
                   string val1 = e.CellValue1?.ToString() ?? "";
                   string val2 = e.CellValue2?.ToString() ?? "";
                   result = string.Compare(val1, val2);
                }
                e.SortResult = result;
                e.Handled = true;
            }
        }

        private void FormMain_FormClosing(object sender, FormClosingEventArgs e) { }
    }

    // Dark mode menu color configuration
    public class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(32, 32, 32); } }
        public override Color MenuItemSelected { get { return Color.FromArgb(190, 190, 190); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(190, 190, 190); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(190, 190, 190); } }
        public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(160, 160, 160); } }
        public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(160, 160, 160); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(32, 32, 32); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(32, 32, 32); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(32, 32, 32); } }
        public override Color MenuBorder { get { return Color.FromArgb(70, 70, 70); } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color ToolStripBorder { get { return Color.FromArgb(70, 70, 70); } }
    }
}