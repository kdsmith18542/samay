export interface TrackedIssue {
  id: string;
  title: string;
  description: string;
  status: 'open' | 'in-progress' | 'needs-review' | 'done';
  priority: 'low' | 'medium' | 'high' | 'critical';
  createdAt: string;
  updatedAt: string;
  tags?: string[];
  assignee?: string;
}

export interface CreateIssueDto {
  title: string;
  description: string;
  status?: 'open' | 'in-progress' | 'needs-review' | 'done';
  priority?: 'low' | 'medium' | 'high' | 'critical';
  tags?: string[];
  assignee?: string;
}

export interface UpdateIssueDto {
  title?: string;
  description?: string;
  status?: 'open' | 'in-progress' | 'needs-review' | 'done';
  priority?: 'low' | 'medium' | 'high' | 'critical';
  tags?: string[];
  assignee?: string;
}

export interface IssueFilterOptions {
  status?: 'open' | 'in-progress' | 'needs-review' | 'done';
  priority?: 'low' | 'medium' | 'high' | 'critical';
  assignee?: string;
  tags?: string[];
  search?: string;
  page?: number;
  pageSize?: number;
  sortBy?: string;
  sortOrder?: 'asc' | 'desc';
}

export interface PaginatedResponse<T> {
  data: T[];
  total: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

export interface IIssueService {
  getIssues(filter?: IssueFilterOptions): Promise<PaginatedResponse<TrackedIssue>>;
  getIssue(id: string): Promise<TrackedIssue | null>;
  createIssue(issue: CreateIssueDto): Promise<TrackedIssue>;
  updateIssue(id: string, issue: UpdateIssueDto): Promise<TrackedIssue>;
  deleteIssue(id: string): Promise<void>;
  searchIssues(query: string, options?: IssueFilterOptions): Promise<TrackedIssue[]>;
  exportIssues(format: 'json' | 'csv', filter?: IssueFilterOptions): Promise<string | Blob>;
  getIssueStats(filter?: IssueFilterOptions): Promise<{
    total: number;
    byStatus: Record<string, number>;
    byPriority: Record<string, number>;
  }>;
}

export interface ISimpleMessageService {
  info(message: string): void;
  warn(message: string): void;
  error(message: string): void;
  showProgress(message: string): void;
  hideProgress(): void;
} 