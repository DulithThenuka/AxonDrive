using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AxonDrive.Application.DTOs;
using AxonDrive.Application.Interfaces;
using System.Collections.ObjectModel;

namespace FleetPro.WPF.ViewModels;

public partial class DriversViewModel : ObservableObject
{
    private readonly IDriverService _driverService;

    private List<DriverListItemDto> _allDrivers = new();

    [ObservableProperty]
    private ObservableCollection<DriverListItemDto> drivers = new();

    [ObservableProperty]
    private DriverListItemDto? selectedDriver;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private bool hasSelectedDriver;

    public event EventHandler? AddDriverRequested;
    public event EventHandler<int>? AssignVehicleRequested;

    public event EventHandler<int>? CompleteAssignmentRequested;

    public event EventHandler<int>? EditDriverRequested;

    public DriversViewModel(IDriverService driverService)
    {
        _driverService = driverService;
    }

    partial void OnSelectedDriverChanged(DriverListItemDto? value)
    {
        HasSelectedDriver = value is not null;
    }

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
    }

    public async Task LoadAsync()
    {
        try
        {
            IsLoading = true;
            StatusMessage = string.Empty;

            var result = await _driverService.GetAllAsync();

            _allDrivers = result.ToList();

            ApplyFilter();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to load drivers: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyFilter()
    {
        var query = SearchText.Trim();

        IEnumerable<DriverListItemDto> filtered = _allDrivers;

        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = _allDrivers.Where(d =>
                d.EmployeeNumber.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.FullName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.LicenseNumber.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (d.Branch?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                d.Status.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        Drivers = new ObservableCollection<DriverListItemDto>(filtered);
    }

    [RelayCommand]
    private void AddDriver()
    {
        AddDriverRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void AssignVehicle()
    {
        if (SelectedDriver is null)
            return;

        AssignVehicleRequested?.Invoke(this, SelectedDriver.DriverId);
    }

    [RelayCommand]
    private async Task Refresh()
    {
        await LoadAsync();
    
    }

    [RelayCommand]
private void CompleteAssignment()
{
    if (SelectedDriver is null)
        return;

    if (!SelectedDriver.HasActiveAssignment)
        return;

    if (!SelectedDriver.ActiveAssignmentId.HasValue)
        return;

    CompleteAssignmentRequested?.Invoke(
        this,
        SelectedDriver.ActiveAssignmentId.Value);
}
[RelayCommand]
private void EditDriver()
{
    if (SelectedDriver is null)
        return;

    EditDriverRequested?.Invoke(
        this,
        SelectedDriver.DriverId);
}
}