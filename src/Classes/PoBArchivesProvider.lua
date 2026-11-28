-- Compatibility facade: public-build browsing and recommendations are not part of evryBuild.
---@class PoBArchivesProvider: ExtBuildListProvider
local Provider = newClass("PoBArchivesProvider", "ExtBuildListProvider")
function Provider:PoBArchivesProvider()
	self:ExtBuildListProvider({})
	self.buildList = {}
	return self
end
function Provider:GetApiUrl() return nil end
function Provider:GetPageUrl() return nil end
function Provider:GetRecommendations() self.statusMsg = "External build browsing is not available in evryBuild." end
function Provider:GetBuilds() self:GetRecommendations() end
